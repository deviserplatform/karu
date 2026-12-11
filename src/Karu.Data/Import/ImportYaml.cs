using System.Text;
using System.Text.RegularExpressions;

namespace Karu.Data.Import;

/// <summary>One field of an imported entity, ready to be written.</summary>
/// <param name="Name">The field name.</param>
/// <param name="Type">A type word (<c>int</c>, <c>string</c>, ...) or, for a reference, the target entity name.</param>
/// <param name="Required">Written as the short form without <c>?</c>, or <c>required: true</c> in the long form.</param>
/// <param name="Unique">A single-column unique index.</param>
/// <param name="Column">The storage column name.</param>
/// <param name="PhysicalType">The storage <c>type:</c>, or null.</param>
internal sealed record ImportFieldEntry(
    string Name, string Type, bool Required, bool Unique, int? Max, int? Precision, int? Scale, string Column, string? PhysicalType);

/// <summary>One imported entity, ready to be written.</summary>
internal sealed record ImportEntityEntry(
    string Name,
    string Table,
    string IdColumn,
    string? Generate,
    string? IdType,
    IReadOnlyList<ImportFieldEntry> Fields,
    IReadOnlyList<string> Ignore,
    bool ReadOnly,
    string KeyType = ImportKeyTypes.Int,
    bool Assigned = false,
    int? KeyMax = null,
    IReadOnlyList<string>? KeyFields = null)
{
    /// <summary>The value of the application file <c>id:</c> line, or null for a generated integer key (no line).</summary>
    public string? IdDeclaration =>
        KeyType == ImportKeyTypes.Uuid && !Assigned ? ImportKeyTypes.Uuid
        : KeyType == ImportKeyTypes.Int && !Assigned ? null
        : "{ " + string.Join(", ", new[] { "type: " + KeyType, "assigned: true", KeyMax is { } max ? $"max: {max}" : null }.OfType<string>()) + " }";
}

/// <summary>The key type words of the application file.</summary>
internal static class ImportKeyTypes
{
    public const string Int = "int";
    public const string Uuid = "uuid";
    public const string String = "string";

    /// <summary>The noun phrase of a reference warning: <c>an integer</c>, <c>a uuid</c>, <c>a string</c>.</summary>
    public static string Article(string keyType) => keyType switch { Uuid => "a uuid", String => "a string", _ => "an integer" };
}

/// <summary>Writes the application and storage files in the model style (add-db-import design D8), so that
/// <c>ModelFormatter.Format</c> returns them unchanged. <c>Karu.Data</c> cannot call the formatter.</summary>
internal static partial class ImportYaml
{
    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_$-]*(\(\d+\))?$")]
    private static partial Regex PlainRegex();

    [GeneratedRegex(@"^(true|false|null|~|yes|no|on|off|y|n)$", RegexOptions.IgnoreCase)]
    private static partial Regex ReservedWordRegex();

    /// <summary>A plain scalar, or a single-quoted one where YAML 1.2 would read another type or a syntax character.</summary>
    public static string Scalar(string value)
    {
        if (PlainRegex().IsMatch(value) && !ReservedWordRegex().IsMatch(value) && !value.EndsWith('-')) return value;
        if (!value.Any(char.IsControl)) return "'" + value.Replace("'", "''") + "'";
        var sb = new StringBuilder("\"");
        foreach (var c in value)
        {
            if (c is '"' or '\\') sb.Append('\\').Append(c);
            else if (c < ' ') sb.Append($"\\u{(int)c:x4}");
            else sb.Append(c);
        }
        return sb.Append('"').ToString();
    }

    public static string App(IReadOnlyList<ImportEntityEntry> entities)
    {
        if (entities.Count == 0) return "entities: {}\n";
        var sb = new StringBuilder("entities:\n");
        for (var i = 0; i < entities.Count; i++)
        {
            if (i > 0) sb.Append('\n');
            var e = entities[i];
            sb.Append("  ").Append(Scalar(e.Name)).Append(":\n");
            if (e.KeyFields is not null) sb.Append("    key: [").Append(string.Join(", ", e.KeyFields.Select(Scalar))).Append("]\n");
            else if (e.IdDeclaration is { } id) sb.Append("    id: ").Append(id).Append('\n');
            if (e.Fields.Count == 0)
            {
                sb.Append("    fields: {}\n");
                continue;
            }
            sb.Append("    fields:\n");
            foreach (var f in e.Fields) sb.Append("      ").Append(Scalar(f.Name)).Append(": ").Append(FieldValue(f)).Append('\n');
        }
        return sb.ToString();
    }

    private static string FieldValue(ImportFieldEntry f)
    {
        var type = Scalar(f.Type);
        if (!f.Unique && f.Max is null && f.Precision is null && f.Scale is null) return f.Required ? type : type + "?";
        var parts = new List<string> { "type: " + type };
        if (f.Required) parts.Add("required: true");
        if (f.Unique) parts.Add("unique: true");
        if (f.Max is { } max) parts.Add($"max: {max}");
        if (f.Precision is { } precision) parts.Add($"precision: {precision}");
        if (f.Scale is { } scale) parts.Add($"scale: {scale}");
        return "{ " + string.Join(", ", parts) + " }";
    }

    public static string Storage(string dialect, string? schema, IReadOnlyList<ImportEntityEntry> entities)
    {
        var sb = new StringBuilder("dialect: ").Append(Scalar(dialect)).Append('\n');
        if (entities.Count == 0) return sb.Append("entities: {}\n").ToString();
        sb.Append("entities:\n");
        foreach (var e in entities)
        {
            sb.Append("  ").Append(Scalar(e.Name)).Append(":\n");
            sb.Append("    mode: mapped\n");
            if (schema is not null) sb.Append("    schema: ").Append(Scalar(schema)).Append('\n');
            sb.Append("    table: ").Append(Scalar(e.Table)).Append('\n');
            if (e.KeyFields is null)
            {
                var id = new List<string> { "column: " + Scalar(e.IdColumn) };
                if (e.Generate is not null) id.Add("generate: " + e.Generate);
                if (e.IdType is not null) id.Add("type: " + Scalar(e.IdType));
                sb.Append("    id: { ").Append(string.Join(", ", id)).Append(" }\n");
            }
            if (e.Fields.Count > 0)
            {
                sb.Append("    columns:\n");
                foreach (var f in e.Fields)
                {
                    sb.Append("      ").Append(Scalar(f.Name)).Append(": ");
                    sb.Append(f.PhysicalType is null
                        ? Scalar(f.Column)
                        : $"{{ column: {Scalar(f.Column)}, type: {Scalar(f.PhysicalType)} }}");
                    sb.Append('\n');
                }
            }
            if (e.Ignore.Count > 0) sb.Append("    ignore: [").Append(string.Join(", ", e.Ignore.Select(Scalar))).Append("]\n");
            if (e.ReadOnly) sb.Append("    readOnly: true\n");
        }
        return sb.ToString();
    }
}
