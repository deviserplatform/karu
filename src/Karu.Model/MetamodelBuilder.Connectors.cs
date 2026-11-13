using System.Xml;
using Karu.Metamodel;
using Karu.Metamodel.Infra;
using Karu.Model.Yaml;

namespace Karu.Model;

public static partial class MetamodelBuilder
{
    // ---- ports and connector bindings (the schema has checked the shape; the port rules check the meaning) ----
    // Semantically invalid input never throws and never reaches a constructor that would refuse it:
    //  - a port field whose type is not a scalar or a known value object (typo, entity, enum, ref, id) is left out of its
    //    operation (KARU929 reports it);
    //  - `uses` is read only for command handlers (any other kind gets none; KARU930 reports it); names are qualified with
    //    the feature, an item that is repeated after qualifying is dropped (KARU930), and an unknown port is kept as written;
    //  - a binding key is kept exactly as written (qualified or not, declared or not; KARU708 reports it), a binding with no
    //    adapter and a setting that is not exactly one of setting/secret is left out;
    //  - a timeout that XmlConvert.ToTimeSpan cannot parse (or an empty one) becomes PortBindingDef.DefaultTimeout; a
    //    parsable value is kept even when outside 1 to 30 s (KARU708 reports both).

    static readonly FieldType[] PortScalars =
        [FieldType.String, FieldType.Int, FieldType.Decimal, FieldType.Bool, FieldType.Date, FieldType.DateTime];

    /// <summary>The ports of one feature's <c>ports:</c> in declaration order.</summary>
    static IReadOnlyList<PortDef> BuildPorts(string feature, YMap root, IReadOnlyDictionary<string, ValueObjectDef> valueObjects)
    {
        var ports = new List<PortDef>();
        foreach (var (key, node) in (root["ports"] as YMap)?.Entries ?? [])
        {
            if (node is not YMap port || port["operations"] is not YMap operations) continue;
            var defs = new List<PortOperationDef>();
            foreach (var (operation, body) in operations.Entries)
            {
                var map = body as YMap;
                defs.Add(new PortOperationDef(operation.Value, PortFields(feature, map?["input"] as YMap, valueObjects),
                    PortFields(feature, map?["output"] as YMap, valueObjects)));
            }
            ports.Add(new PortDef(key.Value, feature, defs));
        }
        return ports;
    }

    static IReadOnlyList<PortFieldDef> PortFields(string feature, YMap? fields, IReadOnlyDictionary<string, ValueObjectDef> valueObjects)
    {
        var result = new List<PortFieldDef>();
        foreach (var (name, typeNode) in fields?.Entries ?? [])
        {
            if (OptionalText(typeNode) is not { Length: > 0 } type) continue;
            if (Rules.FieldRules.TypeOf(type) is { } scalar)
            {
                if (PortScalars.Contains(scalar)) result.Add(new PortFieldDef(name.Value, scalar));
            }
            else if (valueObjects.TryGetValue(Qualify(feature, type), out var vo))
                result.Add(new PortFieldDef(name.Value, FieldType.Value, vo.QualifiedName, vo.Fields));
        }
        return result;
    }

    /// <summary>The ports a command handler uses, qualified, each once; null when it lists none.</summary>
    static IReadOnlyList<string>? PortUses(string feature, YNode? uses)
    {
        if (uses is not YSeq seq) return null;
        var names = new List<string>();
        foreach (var item in seq.Items)
            if (OptionalText(item) is { Length: > 0 } text && Qualify(feature, text) is var qualified && !names.Contains(qualified))
                names.Add(qualified);
        return names.Count == 0 ? null : names;
    }

    /// <summary>The bindings of <c>infra/connectors.yaml</c>, or <see cref="ConnectorBindingDef.Empty"/> without the file.</summary>
    static ConnectorBindingDef BuildConnectorBinding(LoadedModel loaded)
    {
        if (loaded.Connectors?.Root is not YMap root) return ConnectorBindingDef.Empty;
        var bindings = new List<PortBindingDef>();
        foreach (var (key, node) in (root["bindings"] as YMap)?.Entries ?? [])
        {
            if (node is not YMap binding || OptionalText(binding["adapter"]) is not { Length: > 0 } adapter || key.Value.Length == 0) continue;
            var settings = new List<SettingRefDef>();
            foreach (var (name, value) in (binding["settings"] as YMap)?.Entries ?? [])
            {
                if (value is not YMap map) continue;
                var setting = OptionalText(map["setting"]);
                var secret = OptionalText(map["secret"]);
                if (!string.IsNullOrEmpty(setting) && map["secret"] == null) settings.Add(new SettingRefDef(name.Value, SettingSource.Setting, setting));
                else if (!string.IsNullOrEmpty(secret) && map["setting"] == null) settings.Add(new SettingRefDef(name.Value, SettingSource.Secret, secret));
            }
            bindings.Add(new PortBindingDef(key.Value, adapter, settings, Timeout(OptionalText(binding["timeout"]))));
        }
        return bindings.Count == 0 ? ConnectorBindingDef.Empty : new ConnectorBindingDef(bindings);
    }

    /// <summary>An ISO 8601 duration; the default when absent, empty or not a duration. Range is the rule's concern.</summary>
    static TimeSpan Timeout(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return PortBindingDef.DefaultTimeout;
        try { return XmlConvert.ToTimeSpan(text); }
        catch (Exception e) when (e is FormatException or OverflowException) { return PortBindingDef.DefaultTimeout; }
    }
}
