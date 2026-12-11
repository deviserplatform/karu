using System.Globalization;
using System.Text;
using System.Text.Json;
using Karu.Metamodel;

namespace Karu.Data.Migrations;

/// <param name="References">Target table of a reference column; null otherwise.</param>
/// <param name="Owner">True only for an aggregate child's owner reference column.</param>
/// <param name="Key">An <c>id</c> column's key type (<c>int</c>, <c>uuid</c>, <c>string</c>) when the entity declares something other
/// than the default id; a reference column's target key type when it is not <c>int</c>; null otherwise (add-record-keys D5).</param>
/// <param name="Assigned">True when the entity's declared id is assigned (<c>id</c> column only).</param>
/// <param name="Max">A string id's maximum length (<c>id</c> column only).</param>
public sealed record SnapshotColumn(string Name, string FieldType, bool Required, bool Unique, int Precision, int Scale, string? References = null, bool Owner = false,
    string? Key = null, bool Assigned = false, int? Max = null);

/// <summary>The snapshot file has a format version this build cannot read (design D6).</summary>
public sealed class SnapshotFormatException(int version) : FormatException(Text(version))
{
    public int Version { get; } = version;

    /// <summary>The regenerate-and-recreate message shown by <c>karu migrations add</c> and the startup check.</summary>
    public static string Text(int version) =>
        $"Model snapshot format {version} is not supported (expected {ModelSnapshot.FormatVersion}): regenerate the migrations " +
        "(delete the migrations folder and run `karu migrations add`) and recreate the development database " +
        "(delete the database file and run `karu migrate`).";
}

public sealed record SnapshotTable(string Entity, string Table, IReadOnlyList<SnapshotColumn> Columns)
{
    /// <summary>The source entity when the snapshot was computed from a metamodel (not when parsed from JSON).</summary>
    public EntityDef? Source { get; init; }
}

/// <summary>Dialect-neutral record of the storage-relevant metamodel (design §7). Records field types, not SQL types.
/// Columns come from <see cref="EntityDef.Columns"/>: a stored computed field is an ordinary column, a computed field
/// that is not stored is absent, and the computed flag is not recorded (add-extension-sdk D9).</summary>
public sealed record ModelSnapshot(IReadOnlyList<SnapshotTable> Tables)
{
    public const int FormatVersion = 2;
    public const string FileName = "model-snapshot.json";

    public static ModelSnapshot Empty { get; } = new([]);

    /// <summary>Managed entities only: a mapped entity's table is not Karu's to create (add-storage-mapping D14).</summary>
    public static ModelSnapshot From(IEnumerable<EntityDef> entities) =>
        new([.. entities.Where(e => !e.IsMapped).Select(e => new SnapshotTable(
            e.QualifiedName, e.Table,
            [.. e.Fields.SelectMany(f => f.ValueObject is not null
                ? f.Parts.Select(part => (Field: part, Name: f.StorageName(part), Owner: false))
                : f.HasColumn ? [(Field: f, Name: f.Name, Owner: f.IsPlatform && e.OwnerField == f)] : [])
                .Select(x => new SnapshotColumn(
                    x.Name, TypeName(x.Field.Type), x.Field.Required, x.Field.Unique,
                    x.Field.Type == FieldType.Decimal ? x.Field.Precision : 0,
                    x.Field.Type == FieldType.Decimal ? x.Field.Scale : 0,
                    x.Field.Target?.Table, x.Owner,
                    KeyName(e, x.Field), x.Field.Type == FieldType.Id && e.Key.Source == KeySource.Declared && e.Key.Assigned,
                    x.Field.Type == FieldType.Id && e.Key.Source == KeySource.Declared ? e.Key.MaxLength : null))]) { Source = e })]);

    /// <summary>The snapshot <c>key</c> of a column (D5): for the id, the declared key type when it is not the default
    /// integer id (an assigned integer id writes <c>int</c>); for a reference, the target's key type when it is not integer.</summary>
    private static string? KeyName(EntityDef entity, FieldDef field) => field.Type switch
    {
        FieldType.Id when entity.Key.Source == KeySource.Declared && (entity.Key.Type != KeyType.Int || entity.Key.Assigned) => KeyText(entity.Key.Type),
        FieldType.Ref when field.Target is { KeyType: not KeyType.Int } target => KeyText(target.KeyType),
        _ => null,
    };

    /// <summary>The snapshot spelling of a key type.</summary>
    public static string KeyText(KeyType type) => type switch
    {
        KeyType.Int => "int",
        KeyType.Uuid => "uuid",
        KeyType.String => "string",
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };

    /// <summary>The key type named by a snapshot <c>key</c> property; absent means integer.</summary>
    public static KeyType ParseKey(string? text) => text switch
    {
        null or "int" => KeyType.Int,
        "uuid" => KeyType.Uuid,
        "string" => KeyType.String,
        _ => throw new FormatException($"Unknown snapshot key type '{text}'"),
    };

    private static string TypeName(FieldType t) => char.ToLowerInvariant(t.ToString()[0]) + t.ToString()[1..];

    /// <summary>Stable text: declaration order, 2-space indent, LF, one trailing newline.</summary>
    public string ToJson()
    {
        var sb = new StringBuilder();
        sb.Append("{\n  \"formatVersion\": ").Append(FormatVersion).Append(",\n  \"tables\": [");
        for (var i = 0; i < Tables.Count; i++)
        {
            var t = Tables[i];
            sb.Append(i == 0 ? "\n" : ",\n").Append("    {\n");
            sb.Append("      \"entity\": ").Append(Str(t.Entity)).Append(",\n");
            sb.Append("      \"table\": ").Append(Str(t.Table)).Append(",\n");
            sb.Append("      \"columns\": [");
            for (var j = 0; j < t.Columns.Count; j++)
            {
                var c = t.Columns[j];
                sb.Append(j == 0 ? "\n" : ",\n");
                sb.Append("        { \"name\": ").Append(Str(c.Name))
                  .Append(", \"fieldType\": ").Append(Str(c.FieldType))
                  .Append(", \"required\": ").Append(c.Required ? "true" : "false")
                  .Append(", \"unique\": ").Append(c.Unique ? "true" : "false")
                  .Append(", \"precision\": ").Append(c.Precision.ToString(CultureInfo.InvariantCulture))
                  .Append(", \"scale\": ").Append(c.Scale.ToString(CultureInfo.InvariantCulture))
                  .Append(", \"references\": ").Append(c.References is null ? "null" : Str(c.References));
                if (c.Key is not null) sb.Append(", \"key\": ").Append(Str(c.Key));
                if (c.Assigned) sb.Append(", \"assigned\": true");
                if (c.Max is { } max) sb.Append(", \"max\": ").Append(max.ToString(CultureInfo.InvariantCulture));
                if (c.Owner) sb.Append(", \"owner\": true");
                sb.Append(" }");
            }
            sb.Append(t.Columns.Count == 0 ? "]\n" : "\n      ]\n").Append("    }");
        }
        sb.Append(Tables.Count == 0 ? "]\n}\n" : "\n  ]\n}\n");
        return sb.ToString();
    }

    private static string Str(string s) => JsonSerializer.Serialize(s);

    public static ModelSnapshot Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var version = root.GetProperty("formatVersion").GetInt32();
        if (version != FormatVersion) throw new SnapshotFormatException(version);
        return new([.. root.GetProperty("tables").EnumerateArray().Select(t => new SnapshotTable(
            t.GetProperty("entity").GetString()!, t.GetProperty("table").GetString()!,
            [.. t.GetProperty("columns").EnumerateArray().Select(c => new SnapshotColumn(
                c.GetProperty("name").GetString()!, c.GetProperty("fieldType").GetString()!,
                c.GetProperty("required").GetBoolean(), c.GetProperty("unique").GetBoolean(),
                c.GetProperty("precision").GetInt32(), c.GetProperty("scale").GetInt32(),
                c.GetProperty("references").GetString(), c.TryGetProperty("owner", out var owner) && owner.GetBoolean(),
                c.TryGetProperty("key", out var key) ? key.GetString() : null,
                c.TryGetProperty("assigned", out var assigned) && assigned.GetBoolean(),
                c.TryGetProperty("max", out var max) ? max.GetInt32() : null))]))]);
    }

    /// <summary>Reads the snapshot file; a missing file is the empty schema.</summary>
    public static ModelSnapshot Load(string path) =>
        File.Exists(path) ? Parse(File.ReadAllText(path)) : Empty;
}
