using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Karu.Data.Dialect;

namespace Karu.Data.Records;

/// <summary>
/// Typed values as the data-API body JSON that <see cref="FieldRules"/> accepts for the same type (shared by the
/// command <c>sets</c> check and, later, subscriber writes, add-handlers-and-events D8).
/// </summary>
internal static class BodyJson
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>One typed value: string, bool, int, long, decimal (as exact text), <see cref="DateOnly"/>,
    /// <see cref="DateTime"/> (UTC, 7 fraction digits, Z) or null.</summary>
    /// <exception cref="NotSupportedException">Any other type.</exception>
    public static JsonNode? ToNode(object? value) => value switch
    {
        null => null,
        string s => JsonValue.Create(s),
        bool b => JsonValue.Create(b),
        int i => JsonValue.Create(i),
        long l => JsonValue.Create(l),
        decimal d => JsonValue.Create(d.ToString(Inv)),
        DateOnly d => JsonValue.Create(d.ToString(StorageValues.DateFormat, Inv)),
        DateTime dt => JsonValue.Create(dt.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", Inv)),
        // A uuid or string key (id or reference) read from an extension effect: the key text, as the data API takes it.
        Karu.Extensions.Sdk.RecordKey k => KeyValues.ToJsonNode(k),
        _ => throw new NotSupportedException(value.GetType().Name),
    };

    /// <summary>A body object of <paramref name="values"/> in their order, each written with <see cref="ToNode"/>.</summary>
    public static JsonElement ToElement(IEnumerable<KeyValuePair<string, object?>> values)
    {
        var json = new JsonObject();
        foreach (var (name, value) in values) json[name] = ToNode(value);
        return JsonSerializer.SerializeToElement(json);
    }
}
