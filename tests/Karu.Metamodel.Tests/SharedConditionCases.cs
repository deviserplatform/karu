using System.Text.Json;
using Karu.Metamodel;

namespace Karu.Metamodel.Tests;

/// <summary>Loads tests/shared/condition-cases.json (copied next to the test assembly) and turns its records into the
/// metamodel's typed values.</summary>
internal static class SharedConditionCases
{
    public sealed record Case(string Name, JsonElement Record, JsonElement Condition, bool Expected);

    private static readonly Lazy<JsonDocument> Doc = new(() =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "shared", "condition-cases.json"))));

    public static JsonElement Root => Doc.Value.RootElement;

    public static IReadOnlyList<Case> All { get; } = Root.GetProperty("cases").EnumerateArray()
        .Select(c => new Case(c.GetProperty("name").GetString()!, c.GetProperty("record"), c.GetProperty("condition"),
            c.GetProperty("expected").GetBoolean())).ToList();

    public static Case Find(string name) => All.Single(c => c.Name == name);

    public static IEnumerable<object[]> Names => All.Select(c => new object[] { c.Name });

    /// <summary>The fixture entity's fields, by name.</summary>
    public static IReadOnlyDictionary<string, FieldDef> Fields { get; } = Root.GetProperty("fields").EnumerateArray()
        .Select(f =>
        {
            var name = f.GetProperty("name").GetString()!;
            var type = f.GetProperty("type").GetString() switch
            {
                "string" => FieldType.String, "int" => FieldType.Int, "decimal" => FieldType.Decimal, "bool" => FieldType.Bool,
                "date" => FieldType.Date, "datetime" => FieldType.DateTime, "enum" => FieldType.Enum, "ref" => FieldType.Ref,
                var other => throw new InvalidOperationException("Unknown fixture type " + other),
            };
            var values = f.TryGetProperty("values", out var v) ? v.EnumerateArray().Select(x => x.GetString()!).ToArray() : null;
            return new FieldDef(name, type, Naming.Column(name), Label.ForField("shop", "Item", name), enumValues: values,
                target: type == FieldType.Ref ? new ReferenceTarget("Shop.Brand", "shop_brand") : null);
        }).ToDictionary(f => f.Name);

    public static FieldDef? FieldOf(string path) => Fields.GetValueOrDefault(path);

    /// <summary>The typed value of a record field; null when missing or null.</summary>
    public static object? Typed(JsonElement record, string field)
    {
        if (!record.TryGetProperty(field, out var v) || v.ValueKind == JsonValueKind.Null) return null;
        return Fields[field].Type switch
        {
            FieldType.String or FieldType.Enum => v.GetString(),
            FieldType.Int or FieldType.Ref or FieldType.Id => v.GetInt64(),
            FieldType.Decimal => decimal.Parse(v.GetString()!, System.Globalization.CultureInfo.InvariantCulture),
            FieldType.Bool => v.GetBoolean(),
            FieldType.Date => DateOnly.ParseExact(v.GetString()!, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            FieldType.DateTime => DateTimeOffset.Parse(v.GetString()!, System.Globalization.CultureInfo.InvariantCulture).UtcDateTime,
            var t => throw new InvalidOperationException("Unexpected fixture type " + t),
        };
    }
}
