namespace Karu.Metamodel.Infra;

/// <summary>The notification channel binding, built from <c>infra/notifications.yaml</c>. Part of the infrastructure
/// model and kept apart from <see cref="AppModel"/> like <see cref="IdentityDef"/>: the application model never names a channel.</summary>
public sealed record NotificationBindingDef
{
    public const string InAppAdapter = "InAppChannel";
    public const string LogAdapter = "LogChannel";

    readonly IReadOnlyList<ChannelBindingDef> _channels;
    readonly IReadOnlyList<string> _defaults;

    /// <summary>Refuses null lists. Semantic errors (an undeclared default, no in-app channel) are not refused here:
    /// the model rules report them (KARU707).</summary>
    public NotificationBindingDef(IReadOnlyList<ChannelBindingDef> channels, IReadOnlyList<string> defaults)
    {
        _channels = Array.AsReadOnly((channels ?? throw new ArgumentNullException(nameof(channels))).ToArray());
        _defaults = Array.AsReadOnly((defaults ?? throw new ArgumentNullException(nameof(defaults))).ToArray());
    }

    /// <summary>Declared channels in file order.</summary>
    public IReadOnlyList<ChannelBindingDef> Channels => _channels;

    /// <summary>Names of the channels every notification goes through, in file order.</summary>
    public IReadOnlyList<string> Defaults => _defaults;

    /// <summary>The first channel bound to <see cref="InAppAdapter"/>; null only for an invalid binding.</summary>
    public ChannelBindingDef? InApp => _channels.FirstOrDefault(c => c.Adapter == InAppAdapter);

    public ChannelBindingDef? Find(string name) => _channels.FirstOrDefault(c => c.Name == name);

    /// <summary>The binding of a model without <c>infra/notifications.yaml</c>: <c>inApp: InAppChannel</c>, defaults <c>[inApp]</c>.</summary>
    public static NotificationBindingDef Default { get; } = new([new ChannelBindingDef("inApp", InAppAdapter)], ["inApp"]);
}

/// <summary>A channel name bound to an adapter class name.</summary>
public sealed record ChannelBindingDef
{
    /// <summary>Refuses an empty name or adapter.</summary>
    public ChannelBindingDef(string name, string adapter)
    {
        if (string.IsNullOrEmpty(name)) throw new ArgumentException("A channel has a name", nameof(name));
        if (string.IsNullOrEmpty(adapter)) throw new ArgumentException("A channel names its adapter", nameof(adapter));
        Name = name; Adapter = adapter;
    }

    public string Name { get; }
    public string Adapter { get; }
}
