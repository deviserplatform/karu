using System.Globalization;
using System.Text.RegularExpressions;
using Karu.Data.Records;
using Karu.Metamodel;

namespace Karu.Data.Notifications;

/// <summary>Renders the message text of a rule (design D6): each <c>{placeholder}</c> is replaced by the value's API text, as
/// <see cref="RecordJson"/> writes it with JSON strings unquoted. Null and unknown values render empty.</summary>
public static partial class NotificationText
{
    [GeneratedRegex(@"\{([^{}]+)\}")]
    private static partial Regex PlaceholderPattern();

    public static string Render(NotificationDef rule, EntityDef entity, IReadOnlyDictionary<string, object?> record)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(record);
        return PlaceholderPattern().Replace(rule.Message.Text, match => ValueText(entity, record, match.Groups[1].Value));
    }

    private static string ValueText(EntityDef entity, IReadOnlyDictionary<string, object?> record, string path)
    {
        var dot = path.IndexOf('.');
        var name = dot < 0 ? path : path[..dot];
        var field = entity.Fields.FirstOrDefault(f => f.Name == name);
        if (field is null || !record.TryGetValue(name, out var value) || value is null) return "";
        if (dot >= 0)
        {
            if (field.Type != FieldType.Value || value is not IReadOnlyDictionary<string, object?> parts) return "";
            var part = field.Part(path[(dot + 1)..]);
            return part is null ? "" : Text(RecordJson.Format(part, parts.GetValueOrDefault(part.Name)));
        }
        return Text(RecordJson.Format(field, value));
    }

    private static string Text(object? json) => json switch
    {
        null => "",
        string s => s,
        bool b => b ? "true" : "false",
        IReadOnlyDictionary<string, object?> or Dictionary<string, object?> => "", // references and values are refused at load
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => json.ToString() ?? "",
    };
}
