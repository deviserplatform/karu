using System.Text.RegularExpressions;

namespace Karu.Metamodel;

/// <summary>Derives storage names, routes and label text from model names, so builder, UI and migrations agree.</summary>
public static partial class Naming
{
    public const string ReservedPrefix = "karu_";

    [GeneratedRegex("^[a-z][a-z0-9_]*$")]
    private static partial Regex StorageNameRegex();

    [GeneratedRegex("(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])|[-_ ]+")]
    private static partial Regex WordBoundary();

    private static string[] Words(string name) =>
        WordBoundary().Split(name).Where(w => w.Length > 0).ToArray();

    /// <summary>warrantyMonths → warranty_months.</summary>
    public static string SnakeCase(string name) =>
        string.Join('_', Words(name).Select(w => w.ToLowerInvariant()));

    /// <summary>OrderLine → order-line.</summary>
    public static string KebabCase(string name) =>
        string.Join('-', Words(name).Select(w => w.ToLowerInvariant()));

    /// <summary>Feature folder name to qualifier: order-management → OrderManagement.</summary>
    public static string PascalCase(string name) =>
        string.Concat(Words(name).Select(w => char.ToUpperInvariant(w[0]) + w[1..].ToLowerInvariant()));

    /// <summary>Product in feature catalogue → catalogue_product. Rejects the reserved karu_ prefix.</summary>
    public static string Table(string feature, string entity)
    {
        var table = $"{SnakeCase(feature)}_{SnakeCase(entity)}";
        EnsureStorageName(table, "table");
        return table;
    }

    public static string Column(string field)
    {
        var column = SnakeCase(field);
        EnsureStorageName(column, "column");
        return column;
    }

    /// <summary>Column of a reference field: brand → brand_id.</summary>
    public static string ReferenceColumn(string field)
    {
        var column = SnakeCase(field) + "_id";
        EnsureStorageName(column, "column");
        return column;
    }

    /// <summary>Valid storage names match ^[a-z][a-z0-9_]*$ and do not start with karu_.</summary>
    public static void EnsureStorageName(string name, string kind)
    {
        if (name.StartsWith(ReservedPrefix, StringComparison.Ordinal))
            throw new ArgumentException($"The '{ReservedPrefix}' {kind} prefix is reserved for the platform: '{name}'");
        if (!StorageNameRegex().IsMatch(name))
            throw new ArgumentException($"Unsafe {kind} name '{name}'");
    }

    /// <summary>warrantyMonths → "Warranty months"; first word capitalised, acronyms kept.</summary>
    public static string LabelText(string name)
    {
        var words = Words(name);
        if (words.Length == 0) return name;
        var parts = words.Select((w, i) =>
            w.All(char.IsUpper) && w.Length > 1 ? w
            : i == 0 ? char.ToUpperInvariant(w[0]) + w[1..]
            : char.ToLowerInvariant(w[0]) + w[1..]);
        return string.Join(' ', parts);
    }

    /// <summary>English plural for page titles: y→ies, s/x/ch/sh→es, else s.</summary>
    public static string Plural(string word)
    {
        if (word.Length == 0) return word;
        if (word.EndsWith('y') && word.Length > 1 && !"aeiou".Contains(char.ToLowerInvariant(word[^2])))
            return word[..^1] + "ies";
        var lower = word.ToLowerInvariant();
        if (lower.EndsWith('s') || lower.EndsWith('x') || lower.EndsWith("ch") || lower.EndsWith("sh"))
            return word + "es";
        return word + "s";
    }
}
