using System.Collections.Immutable;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Karu.Metamodel.Infra;
using Karu.Model;
using Microsoft.AspNetCore;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Karu.DevIdentityServer;

/// <summary>
/// The development OpenID Connect server (add-oidc-sign-in design D11): OpenIddict in degraded mode with ephemeral keys,
/// one client, PKCE S256 required, no store, no consent. <see cref="Build"/> is what tests host.
/// </summary>
public static class DevServerHost
{
    /// <summary>Runs before OpenIddict's own handlers, so the client is judged before a code or a verifier is looked at.</summary>
    private const int CheckOrder = int.MinValue + 1;

    public const string AuthorizePath = "/connect/authorize";

    public static WebApplication Build(DevServerOptions options, string[]? args = null)
    {
        var root = Path.GetFullPath(options.ModelFolder);
        if (!Directory.Exists(root))
            throw new DevServerStartupException(2, [$"Model folder '{root}' does not exist."]);
        var build = MetamodelBuilder.Build(root);
        if (build.HasErrors)
        {
            var lines = build.Diagnostics.Select(d => d.ToString()).ToList();
            lines.Add("model has errors; fix them (see `karu validate`) before starting the development identity server");
            throw new DevServerStartupException(2, lines);
        }
        var users = build.Identity?.DevUsers ?? [];
        if (users.Count == 0)
            throw new DevServerStartupException(2, [$"The model '{root}' declares no devIdentity users (infra/identity.yaml); add some to sign in with."]);

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args });
        if (!builder.Environment.IsDevelopment())
            throw new DevServerStartupException(2, [DevServerOptions.RefusedMessage]);

        builder.Services.AddOpenIddict().AddServer(server =>
        {
            server.SetAuthorizationEndpointUris("connect/authorize")
                  .SetTokenEndpointUris("connect/token")
                  .AllowAuthorizationCodeFlow()
                  .RequireProofKeyForCodeExchange()
                  .Configure(o => { o.CodeChallengeMethods.Clear(); o.CodeChallengeMethods.Add(CodeChallengeMethods.Sha256); })
                  .RegisterScopes(Scopes.OpenId, Scopes.Profile)
                  .AddEphemeralEncryptionKey()
                  .AddEphemeralSigningKey()
                  .DisableAccessTokenEncryption()
                  .EnableDegradedMode();
            server.UseAspNetCore()
                  .EnableAuthorizationEndpointPassthrough()
                  .DisableTransportSecurityRequirement();

            server.AddEventHandler<OpenIddictServerEvents.ValidateAuthorizationRequestContext>(h => h.UseInlineHandler(context =>
            {
                if (!Same(context.ClientId, options.ClientId))
                    context.Reject(Errors.InvalidClient, "The specified client_id is invalid.");
                else if (!string.Equals(context.RedirectUri, options.RedirectUri, StringComparison.Ordinal))
                    context.Reject(Errors.InvalidRequest, "The specified redirect_uri is invalid.");
                return ValueTask.CompletedTask;
            }).SetOrder(CheckOrder));
            server.AddEventHandler<OpenIddictServerEvents.ValidateTokenRequestContext>(h => h.UseInlineHandler(context =>
            {
                if (!Same(context.ClientId, options.ClientId) || !Same(context.ClientSecret, options.ClientSecret))
                    context.Reject(Errors.InvalidClient, "The specified client credentials are invalid.");
                return ValueTask.CompletedTask;
            }).SetOrder(CheckOrder));
        });

        var app = builder.Build();
        app.MapMethods(AuthorizePath, ["GET", "POST"], (Delegate)((HttpContext http) => Authorize(http, users)));
        return app;
    }

    private static async Task<IResult> Authorize(HttpContext http, IReadOnlyList<DevUserDef> users)
    {
        var request = http.GetOpenIddictServerRequest() ?? throw new InvalidOperationException("The OpenID Connect request cannot be retrieved.");
        var parameters = request.GetParameters()
            .Where(p => p.Key != SignInPage.UserField)
            .Select(p => new KeyValuePair<string, string>(p.Key, p.Value.ToString() ?? ""))
            .ToList();
        var picked = http.Request.HasFormContentType ? (string?)(await http.Request.ReadFormAsync())[SignInPage.UserField] : null;
        if (string.IsNullOrEmpty(picked))
            return Page(SignInPage.Render(AuthorizePath, users, parameters));
        if (users.FirstOrDefault(u => u.Name == picked) is not { } user)
            return Page(SignInPage.Render(AuthorizePath, users, parameters, $"{picked} is not a development user."));

        var identity = new ClaimsIdentity(OpenIddictServerAspNetCoreDefaults.AuthenticationScheme, Claims.Name, "roles");
        identity.AddClaim(new Claim(Claims.Subject, user.Name));
        identity.AddClaim(new Claim(Claims.Name, user.Name));
        foreach (var role in user.Roles) identity.AddClaim(new Claim("roles", role));
        var principal = new ClaimsPrincipal(identity);
        principal.SetScopes(request.GetScopes().Where(s => s is Scopes.OpenId or Scopes.Profile));
        principal.SetDestinations(_ => [Destinations.AccessToken, Destinations.IdentityToken]);
        return Results.SignIn(principal, authenticationScheme: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
    }

    private static IResult Page(string html) => Results.Content(html, "text/html; charset=utf-8");

    /// <summary>Constant-time comparison of two strings (hashed first so the lengths do not leak).</summary>
    private static bool Same(string? a, string b) =>
        a is not null && CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(a)), SHA256.HashData(Encoding.UTF8.GetBytes(b)));
}
