namespace Karu.DevIdentityServer;

/// <summary>Startup cannot proceed; <see cref="ExitCode"/> is 2.</summary>
public sealed class DevServerStartupException(int exitCode, IReadOnlyList<string> messages)
    : Exception(string.Join(Environment.NewLine, messages))
{
    public int ExitCode { get; } = exitCode;
    public IReadOnlyList<string> Messages { get; } = messages;
}

/// <summary>
/// Options of the development server (design D11): <c>--model</c> (required), <c>--client-id</c> (default <c>karu-dev</c>),
/// <c>--redirect-uri</c> (default <c>http://localhost:5180/signin-oidc</c>), the client secret from <c>KARU_OIDC_CLIENT_SECRET</c>.
/// <see cref="ToString"/> never shows the secret.
/// </summary>
public sealed record DevServerOptions(string ModelFolder, string ClientSecret, string ClientId = DevServerOptions.DefaultClientId,
    string RedirectUri = DevServerOptions.DefaultRedirectUri)
{
    public const string DefaultClientId = "karu-dev";
    public const string DefaultRedirectUri = "http://localhost:5180/signin-oidc";
    public const string SecretVariable = "KARU_OIDC_CLIENT_SECRET";
    public const string RefusedMessage = "Karu.DevIdentityServer runs in Development only; start it with --environment Development.";
    public const string NoSecretMessage = "Set KARU_OIDC_CLIENT_SECRET to the client secret the runtime uses.";

    /// <summary>Parses the command line. Refusals, in order: environment, options, secret (model errors and a model without dev users follow in <see cref="DevServerHost.Build"/>).</summary>
    public static DevServerOptions Parse(IReadOnlyList<string> args, Func<string, string?> env)
    {
        string? model = null, clientId = null, redirectUri = null, environment = null;
        string? problem = null;
        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            var eq = arg.IndexOf('=');
            var name = eq > 0 ? arg[..eq] : arg;
            string? Value() => eq > 0 ? arg[(eq + 1)..] : i + 1 < args.Count ? args[++i] : null;
            string? Required()
            {
                var v = Value();
                if (string.IsNullOrEmpty(v)) problem ??= $"{name} needs a value.";
                return v;
            }
            switch (name)
            {
                case "--model": model = Required(); break;
                case "--client-id": clientId = Required(); break;
                case "--redirect-uri": redirectUri = Required(); break;
                case "--environment": environment = Value(); break;
                default: break; // --urls and the like belong to ASP.NET Core configuration
            }
        }
        environment ??= Nonempty(env("ASPNETCORE_ENVIRONMENT")) ?? Nonempty(env("DOTNET_ENVIRONMENT")) ?? "Production";
        if (!string.Equals(environment, "Development", StringComparison.OrdinalIgnoreCase))
            throw new DevServerStartupException(2, [RefusedMessage]);
        if (problem is not null) throw new DevServerStartupException(2, [problem]);
        if (model is null) throw new DevServerStartupException(2, ["No model folder: pass --model <folder>."]);
        var secret = Nonempty(env(SecretVariable));
        if (secret is null) throw new DevServerStartupException(2, [NoSecretMessage]);
        return new DevServerOptions(model, secret, clientId ?? DefaultClientId, redirectUri ?? DefaultRedirectUri);
    }

    public override string ToString() => $"DevServerOptions {{ ModelFolder = {ModelFolder}, ClientId = {ClientId}, RedirectUri = {RedirectUri} }}";

    private static string? Nonempty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
}
