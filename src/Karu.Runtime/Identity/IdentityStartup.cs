using Karu.Extensions.Ports;
using Karu.Metamodel;
using Karu.Metamodel.Infra;
using Karu.Model;
using Karu.Model.Diagnostics;
using Microsoft.Extensions.Configuration;

namespace Karu.Runtime.Identity;

/// <summary>The identity the runtime runs (design D8): the development identity, the OpenID Connect provider, or none.</summary>
public enum IdentityMode { None, Dev, Oidc }

/// <summary>The resolved values of the provider's three lookups. <see cref="ToString"/> never shows them.</summary>
public sealed record IdentityProviderValues(string Authority, string ClientId, string ClientSecret)
{
    public override string ToString() => "IdentityProviderValues { Authority = ***, ClientId = ***, ClientSecret = *** }";
}

/// <summary>Identity selection and startup (add-oidc-sign-in D8): which identity runs, the provider's settings, the
/// registrations and the pipeline hooks <c>RuntimeHost</c> calls around the access gate.</summary>
public static class IdentityStartup
{
    /// <summary>The spec's text of the <c>--identity</c> option with an unknown value.</summary>
    public static string UnknownChoiceMessage(string choice) => $"--identity takes dev or oidc, not '{choice}'.";
    public const string DevNeedsDevIdentityMessage = "--identity dev needs devIdentity in infra/identity.yaml.";
    public const string OidcNeedsProviderMessage = "--identity oidc needs a provider in infra/identity.yaml.";
    public const string DevOnlyInDevelopmentMessage = "--identity dev runs in Development only.";
    /// <summary>Outside Development a model with roles needs a provider (no spec text; see the group 8 notes).</summary>
    public const string ProviderRequiredMessage = "The model declares roles, so outside Development infra/identity.yaml must declare a provider.";
    /// <summary>The provider's lookups are resolved as the port "provider" so the KARU709 text reads <c>provider needs ...</c>.</summary>
    public const string SettingsOwner = "provider";

    /// <summary>Chooses the identity. <paramref name="choice"/> is <c>--identity</c> / <c>KARU_IDENTITY</c> as text.</summary>
    /// <exception cref="RuntimeStartupException">Exit 2 with the message of the spec.</exception>
    public static IdentityMode Select(IdentityDef? identity, string? choice, bool development, bool accessChecks = true)
    {
        var devUsers = identity is { DevUsers.Count: > 0 };
        var provider = identity?.Provider is not null;
        switch (choice)
        {
            case null: break;
            case "dev":
                if (!development) throw new RuntimeStartupException(2, [DevOnlyInDevelopmentMessage]);
                if (!devUsers) throw new RuntimeStartupException(2, [DevNeedsDevIdentityMessage]);
                return IdentityMode.Dev;
            case "oidc":
                if (!provider) throw new RuntimeStartupException(2, [OidcNeedsProviderMessage]);
                if (devUsers && !development) throw new RuntimeStartupException(2, [DevIdentity.RefusedMessage]);
                return IdentityMode.Oidc;
            default:
                throw new RuntimeStartupException(2, [UnknownChoiceMessage(choice)]);
        }
        if (devUsers)
        {
            if (!development) throw new RuntimeStartupException(2, [DevIdentity.RefusedMessage]);
            return IdentityMode.Dev;
        }
        if (provider) return IdentityMode.Oidc;
        if (accessChecks && !development) throw new RuntimeStartupException(2, [ProviderRequiredMessage]);
        return IdentityMode.None;
    }

    /// <summary>Resolves authority, client id and client secret like connector settings (configuration; environment; in
    /// Development the user secrets store for secrets). Only call for <see cref="IdentityMode.Oidc"/>.</summary>
    /// <exception cref="RuntimeStartupException">Exit 2 with one KARU709 line per missing value (at the lookup in
    /// infra/identity.yaml, naming the key, never a value) and the usual fix line.</exception>
    public static IdentityProviderValues ResolveProvider(WebApplicationBuilder builder, LoadedModel loaded, string modelName,
        IdentityProviderDef provider, Func<string, string?> env)
    {
        Func<string, string?>? userSecrets = null;
        var secretsId = UserSecretsId.For(modelName);
        if (builder.Environment.IsDevelopment())
        {
            builder.Configuration.AddUserSecrets(secretsId, reloadOnChange: false);
            var store = new ConfigurationBuilder().AddUserSecrets(secretsId, reloadOnChange: false).Build();
            userSecrets = name => store[name];
        }
        var lookups = new[] { provider.Authority, provider.ClientId, provider.ClientSecret };
        var binding = new ConnectorBindingDef([new PortBindingDef(SettingsOwner, "oidc", lookups, PortBindingDef.DefaultTimeout)]);
        var needed = new Dictionary<string, IReadOnlyList<string>> { [SettingsOwner] = lookups.Select(l => l.Key).ToArray() };
        var configuration = builder.Configuration;
        var resolution = SettingResolver.Resolve(binding, needed, key => configuration[key], env, userSecrets);
        if (resolution.Missing.Count > 0)
        {
            var lines = resolution.Missing
                .Select(m => IdentityPositions.ProviderLookupAt(loaded, m.Key, Codes.SettingMissing, m.Message(secretsId)).ToString())
                .ToList();
            lines.Add(ConnectorStartup.FixLine);
            throw new RuntimeStartupException(2, lines);
        }
        var values = resolution.Values[SettingsOwner];
        return new IdentityProviderValues(values[provider.Authority.Key], values[provider.ClientId.Key], values[provider.ClientSecret.Key]);
    }

    /// <summary>Registers the running identity's scheme: Dev adds the development scheme; Oidc is
    /// <see cref="OidcSession.Configure"/> (cookie session plus OpenID Connect handler); None adds nothing.</summary>
    public static void Configure(WebApplicationBuilder builder, IdentityMode mode, AppModel model, IdentityDef? identity,
        IdentityProviderValues? values, Karu.Extensions.Sdk.IdentityAdapter? adapter, TimeProvider time)
    {
        switch (mode)
        {
            case IdentityMode.Dev:
                builder.Services.AddDevIdentity(identity!);
                break;
            case IdentityMode.Oidc:
                // The identity adapter is handed to the sign-in completion; antiforgery covers provider sessions only (D1.5).
                Antiforgery.Register(builder);
                OidcSession.Configure(builder, identity!.Provider!, values!, mode, time, model, adapter);
                break;
            case IdentityMode.None:
                break;
        }
    }

    /// <summary>Before <c>UseAccessGate</c>: authentication, when an identity runs.</summary>
    public static void UseBeforeGate(WebApplication app, IdentityMode mode)
    {
        if (mode != IdentityMode.None) app.UseAuthentication();
    }

    /// <summary>After <c>UseAccessGate</c>: antiforgery for provider sessions (Oidc mode only; the dev identity is exempt).</summary>
    public static void UseAfterGate(WebApplication app, IdentityMode mode)
    {
        if (mode == IdentityMode.Oidc) Antiforgery.Use(app);
    }

    /// <summary>After the gate and the antiforgery check, before the API endpoints: <c>GET /auth/sign-in</c> in Oidc mode
    /// only (the callback <c>/signin-oidc</c> belongs to the handler).</summary>
    public static void MapEndpoints(WebApplication app, IdentityMode mode)
    {
        if (mode == IdentityMode.Oidc) OidcSession.MapSignIn(app);
    }
}
