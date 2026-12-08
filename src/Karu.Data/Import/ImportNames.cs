using Karu.Metamodel;

namespace Karu.Data.Import;

/// <summary>A derived name and the warning to emit for it, or null.</summary>
public sealed record ImportName(string Name, string? Warning);

/// <summary>The outcome of <see cref="ImportNameScope.Claim"/>.</summary>
/// <param name="Name">The name granted: the wanted name, or the wanted name with the smallest free suffix from 2.</param>
/// <param name="ClashedWith">The source (table or column) that held the wanted name earlier, or null when it was free.</param>
/// <param name="Reserved">True when the wanted name is reserved (<c>id</c>, <c>deletedAt</c>), so there is no earlier source.</param>
public sealed record NameClaim(string Name, string? ClashedWith, bool Reserved)
{
    public bool Clashed => ClashedWith is not null || Reserved;

    /// <summary>The warning text for a clash, or null when there was none.</summary>
    public string? Warning(string wanted) =>
        Reserved ? $"name '{wanted}' is reserved; named '{Name}'"
        : ClashedWith is null ? null
        : $"name '{wanted}' is already used by '{ClashedWith}'; named '{Name}'";
}

/// <summary>Names taken in one scope (the entities of the import, or the fields of one entity), compared ordinally.</summary>
public sealed class ImportNameScope
{
    private readonly Dictionary<string, string> _taken = new(StringComparer.Ordinal);
    private readonly HashSet<string> _reserved;

    public ImportNameScope(IEnumerable<string>? reserved = null) => _reserved = new(reserved ?? [], StringComparer.Ordinal);

    /// <summary>The scope of the fields of an entity: <c>id</c> and <c>deletedAt</c> are taken.</summary>
    public static ImportNameScope ForFields() => new(["id", "deletedAt"]);

    /// <summary>Takes <paramref name="wanted"/> for <paramref name="source"/>; on a clash the smallest free suffix from 2 is added.</summary>
    public NameClaim Claim(string wanted, string source)
    {
        var reserved = _reserved.Contains(wanted);
        var holder = _taken.GetValueOrDefault(wanted);
        var name = wanted;
        for (var n = 2; _reserved.Contains(name) || _taken.ContainsKey(name); n++) name = wanted + n;
        _taken[name] = source;
        return new NameClaim(name, reserved ? null : holder, reserved);
    }
}

/// <summary>Derives entity and field names from table and column names (add-db-import design D3).</summary>
public static class ImportNames
{
    /// <summary>Splits at every non-ASCII-letter-or-digit, at a lowercase-or-digit to uppercase change, and before the last
    /// capital of an uppercase run followed by a lowercase letter. Digits stay with the word before them.</summary>
    public static IReadOnlyList<string> Words(string name)
    {
        var words = new List<string>();
        var start = -1;
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (!IsAscii(c))
            {
                if (start >= 0) words.Add(name[start..i]);
                start = -1;
                continue;
            }
            if (start < 0) { start = i; continue; }
            var prev = name[i - 1];
            var lowerToUpper = char.IsAsciiLetterUpper(c) && (char.IsAsciiLetterLower(prev) || char.IsAsciiDigit(prev));
            var endOfRun = char.IsAsciiLetterUpper(c) && char.IsAsciiLetterUpper(prev)
                && i + 1 < name.Length && char.IsAsciiLetterLower(name[i + 1]);
            if (lowerToUpper || endOfRun)
            {
                words.Add(name[start..i]);
                start = i;
            }
        }
        if (start >= 0) words.Add(name[start..]);
        return words;
    }

    /// <summary><c>order_items</c> → <c>OrderItems</c>. A name starting with a digit gets <c>Table</c>, a name with nothing
    /// usable becomes <c>Table</c>, each with a warning.</summary>
    public static ImportName Entity(string table) => Build(table, first: false, "Table");

    /// <summary><c>unit_price</c> → <c>unitPrice</c>; the prefix for a leading digit or an empty result is <c>column</c>.</summary>
    public static ImportName Field(string column) => Build(column, first: true, "column");

    /// <summary>The field of a reference column: a trailing <c>_id</c> (any case), else <c>ID</c>/<c>Id</c> after a lowercase
    /// letter or digit, is removed (<c>CustomerID</c> → <c>customer</c>); nothing left keeps the full column name.</summary>
    public static ImportName Reference(string column) => Field(StripReference(column));

    /// <summary>The column name without its reference suffix; the column name itself when nothing would be left.</summary>
    public static string StripReference(string column)
    {
        var stripped = column;
        if (column.EndsWith("_id", StringComparison.OrdinalIgnoreCase)) stripped = column[..^3];
        else if (column.Length > 2 && (column.EndsWith("ID", StringComparison.Ordinal) || column.EndsWith("Id", StringComparison.Ordinal))
            && (char.IsAsciiLetterLower(column[^3]) || char.IsAsciiDigit(column[^3]))) stripped = column[..^2];
        return Words(stripped).Count == 0 ? column : stripped;
    }

    /// <summary>Why <paramref name="name"/> cannot be a mapped table or column name, or null (<see cref="Naming.MappedNameProblem"/>).</summary>
    public static string? MappedNameProblem(string name) => Naming.MappedNameProblem(name);

    private static ImportName Build(string source, bool first, string prefix)
    {
        var words = Words(source);
        if (words.Count == 0)
            return new ImportName(prefix, $"name '{source}' has no letters or digits; named '{prefix}'");
        var text = string.Concat(words.Select((w, i) =>
            first && i == 0 ? w.ToLowerInvariant() : char.ToUpperInvariant(w[0]) + w[1..].ToLowerInvariant()));
        if (!char.IsAsciiDigit(text[0])) return new ImportName(text, null);
        var name = prefix + (first ? char.ToUpperInvariant(text[0]) + text[1..] : text);
        return new ImportName(name, $"name '{source}' starts with a digit; named '{name}'");
    }

    private static bool IsAscii(char c) => char.IsAsciiLetterOrDigit(c);
}
