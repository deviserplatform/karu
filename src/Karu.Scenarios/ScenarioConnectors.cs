using Karu.Extensions;
using Karu.Extensions.Ports;
using Karu.Extensions.Sdk;
using Karu.Model;
using Karu.Model.Diagnostics;
using Karu.Model.Extensions;
using Microsoft.Extensions.Configuration;

namespace Karu.Scenarios;

/// <summary>Development configuration only; no web host, identity provider, scheduler or delivery worker.</summary>
internal sealed class ScenarioConnectors : IDisposable
{
    readonly List<IDisposable> _configuration = [];
    public IReadOnlyDictionary<string, PortSettings> Settings { get; private set; } = new Dictionary<string, PortSettings>();
    public SecretRedactor Redactor { get; private set; } = new(Array.Empty<string>());

    public IReadOnlyList<Diagnostic> Resolve(LoadedModel loaded, BuildResult build, ExtensionLoadResult extensions, Func<string, string?> environment)
    {
        if (extensions.Ports.Count == 0) return [];
        var id = UserSecretsId.For(build.Model!.Name);
        // Runtime adds the Development store after the host's normal files/environment configuration.
        var configuration = new ConfigurationBuilder().SetBasePath(loaded.Root)
            .AddJsonFile("appsettings.json", optional: true, reloadOnChange: false)
            .AddJsonFile("appsettings.Development.json", optional: true, reloadOnChange: false)
            .AddEnvironmentVariables().AddUserSecrets(id, reloadOnChange: false).Build();
        if (configuration is IDisposable configured) _configuration.Add(configured);
        var secrets = new ConfigurationBuilder().AddUserSecrets(id, reloadOnChange: false).Build();
        if (secrets is IDisposable store) _configuration.Add(store);
        var needed = extensions.Ports.ToDictionary(p => p.Key, p => p.Value.Settings, StringComparer.Ordinal);
        var result = SettingResolver.Resolve(build.Connectors, needed, name => configuration[name], environment, name => secrets[name]);
        Settings = result.Values;
        Redactor = new SecretRedactor(Settings);
        return Array.AsReadOnly(result.Missing.Select(m => ConnectorPositions.SettingAt(loaded, m.Port, m.Key,
            Codes.SettingMissing, m.Message(id))).ToArray());
    }

    public PortGateway Gateway(Karu.Metamodel.AppModel model, Karu.Metamodel.Infra.ConnectorBindingDef bindings,
        IReadOnlyDictionary<string, BoundAdapter> adapters, Action<PortCallLog>? log = null) => new(model, adapters, bindings, Settings, Redactor.Redact, log);

    public void Dispose()
    {
        foreach (var item in _configuration.AsEnumerable().Reverse()) item.Dispose();
        _configuration.Clear();
    }
}
