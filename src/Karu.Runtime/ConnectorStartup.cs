using Karu.Extensions;
using Karu.Extensions.Ports;
using Karu.Metamodel;
using Karu.Metamodel.Infra;
using Karu.Model;
using Karu.Model.Diagnostics;
using Karu.Model.Extensions;

namespace Karu.Runtime;

/// <summary>
/// Startup of the port connectors (add-connector-ports design D5, D11): resolves the settings the bound adapters
/// declare, refuses to start on missing values (KARU709, exit 2, before any migration) and registers the port gateway
/// and the extension invoker that uses it.
/// </summary>
internal static class ConnectorStartup
{
    /// <summary>The line after the diagnostics of a refused start (the same as for model errors).</summary>
    public const string FixLine = "model has errors; fix them (see `karu validate`) before starting the runtime";

    /// <summary>The Debug line of every port call (never values).</summary>
    public const string CallLogTemplate = "Port {Port}.{Operation} {Outcome} in {Elapsed} ms; request {RequestId}";

    /// <summary>
    /// Resolves the needed settings of <paramref name="extensions"/>.Ports. In Development the user secrets store
    /// <c>karu-&lt;model name&gt;</c> is added to the host configuration and read for secrets; elsewhere it is ignored.
    /// Registers the <see cref="PortGateway"/> (by factory, so the container disposes it) and an
    /// <see cref="InProcessInvoker"/> built from the matched contracts and that gateway.
    /// </summary>
    /// <exception cref="RuntimeStartupException">Exit 2 with one KARU709 diagnostic per missing value, in file order.</exception>
    public static void Configure(WebApplicationBuilder builder, LoadedModel loaded, AppModel model, ConnectorBindingDef connectors,
        ExtensionLoadResult extensions, Func<string, string?> env)
    {
        Func<string, string?>? userSecrets = null;
        if (extensions.Ports.Count > 0 && builder.Environment.IsDevelopment())
        {
            var id = UserSecretsId.For(model.Name);
            builder.Configuration.AddUserSecrets(id, reloadOnChange: false);
            // A separate configuration of only the store: a secret is never read from the rest of the host configuration.
            var store = new ConfigurationBuilder().AddUserSecrets(id, reloadOnChange: false).Build();
            userSecrets = name => store[name];
        }

        var needed = extensions.Ports.ToDictionary(p => p.Key, p => p.Value.Settings, StringComparer.Ordinal);
        var configuration = builder.Configuration;
        var resolution = SettingResolver.Resolve(connectors, needed, key => configuration[key], env, userSecrets);
        if (resolution.Missing.Count > 0)
        {
            var secretsId = UserSecretsId.For(model.Name);
            var lines = resolution.Missing
                .Select(m => ConnectorPositions.SettingAt(loaded, m.Port, m.Key, Codes.SettingMissing, m.Message(secretsId)).ToString())
                .ToList();
            lines.Add(FixLine);
            throw new RuntimeStartupException(2, lines);
        }

        var redactor = new SecretRedactor(resolution.Values);
        builder.Services.AddSingleton(sp =>
        {
            var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger(ApiEndpoints.LogCategory);
            return new PortGateway(model, extensions.Ports, connectors, resolution.Values, redactor.Redact,
                call => logger.LogDebug(CallLogTemplate, call.Port, call.Operation, call.Outcome, (long)Math.Round(call.Elapsed.TotalMilliseconds), call.RequestId));
        });
        builder.Services.AddSingleton(sp => new InProcessInvoker(extensions.Contracts, sp.GetRequiredService<PortGateway>()));
    }
}
