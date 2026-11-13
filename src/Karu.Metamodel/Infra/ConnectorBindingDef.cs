namespace Karu.Metamodel.Infra;

/// <summary>The port bindings, built from <c>infra/connectors.yaml</c>. Part of the infrastructure model and kept apart
/// from <see cref="AppModel"/> like <see cref="NotificationBindingDef"/>: the application model names ports, never adapters
/// or settings.</summary>
public sealed record ConnectorBindingDef
{
    readonly IReadOnlyList<PortBindingDef> _bindings;

    /// <summary>Refuses a null list. Semantic errors (an undeclared or unqualified port, a timeout out of range) are not
    /// refused here: the model rules report them (KARU708).</summary>
    public ConnectorBindingDef(IReadOnlyList<PortBindingDef> bindings) =>
        _bindings = Array.AsReadOnly((bindings ?? throw new ArgumentNullException(nameof(bindings))).ToArray());

    /// <summary>Bindings in file order.</summary>
    public IReadOnlyList<PortBindingDef> Bindings => _bindings;

    /// <summary>The binding of a port by the name written in the file (qualified, e.g. Customers.TaxRegistry), or null.</summary>
    public PortBindingDef? Find(string port) => _bindings.FirstOrDefault(b => b.Port == port);

    /// <summary>The binding of a model without <c>infra/connectors.yaml</c>: no bindings.</summary>
    public static ConnectorBindingDef Empty { get; } = new([]);
}

/// <summary>A port bound to an adapter class, with the settings it reads and its call timeout.</summary>
public sealed record PortBindingDef
{
    public static TimeSpan DefaultTimeout { get; } = TimeSpan.FromSeconds(5);
    public static TimeSpan MinTimeout { get; } = TimeSpan.FromSeconds(1);
    public static TimeSpan MaxTimeout { get; } = TimeSpan.FromSeconds(30);

    readonly IReadOnlyList<SettingRefDef> _settings;

    /// <param name="port">The binding key as written, e.g. Customers.TaxRegistry.</param>
    /// <param name="adapter">The adapter class name, e.g. FakeTaxRegistry.</param>
    /// <param name="settings">The settings in file order.</param>
    /// <param name="timeout">The call timeout; not range-checked here (KARU708 does, see <see cref="MinTimeout"/> and
    /// <see cref="MaxTimeout"/>).</param>
    public PortBindingDef(string port, string adapter, IReadOnlyList<SettingRefDef> settings, TimeSpan timeout)
    {
        if (string.IsNullOrEmpty(port)) throw new ArgumentException("A binding names its port", nameof(port));
        if (string.IsNullOrEmpty(adapter)) throw new ArgumentException("A binding names its adapter", nameof(adapter));
        Port = port;
        Adapter = adapter;
        _settings = Array.AsReadOnly((settings ?? throw new ArgumentNullException(nameof(settings))).ToArray());
        Timeout = timeout;
    }

    public string Port { get; }
    public string Adapter { get; }
    public IReadOnlyList<SettingRefDef> Settings => _settings;
    public TimeSpan Timeout { get; }
}

/// <summary>Where a setting of a binding is looked up: a configuration key or an environment variable. Never a value.</summary>
public sealed record SettingRefDef
{
    public SettingRefDef(string key, SettingSource source, string name)
    {
        if (string.IsNullOrEmpty(key)) throw new ArgumentException("A setting has a key", nameof(key));
        if (string.IsNullOrEmpty(name)) throw new ArgumentException($"Setting '{key}' names where it is looked up", nameof(name));
        if (!Enum.IsDefined(source)) throw new ArgumentOutOfRangeException(nameof(source), source, null);
        Key = key; Source = source; Name = name;
    }

    /// <summary>The setting's name in the binding, e.g. apiKey.</summary>
    public string Key { get; }
    public SettingSource Source { get; }
    /// <summary>The configuration key (<see cref="SettingSource.Setting"/>, e.g. TaxRegistry:BaseUrl) or the environment
    /// variable (<see cref="SettingSource.Secret"/>, e.g. TAX_REGISTRY_API_KEY).</summary>
    public string Name { get; }
}

/// <summary><c>{ setting: Name }</c> reads configuration; <c>{ secret: NAME }</c> reads the environment (and, in
/// Development, the user secrets store).</summary>
public enum SettingSource { Setting, Secret }
