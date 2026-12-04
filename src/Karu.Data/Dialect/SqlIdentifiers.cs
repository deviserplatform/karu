namespace Karu.Data.Dialect;

/// <summary>Quoting of table names that may carry a schema (add-storage-mapping, design D8). The schema and the table are
/// quoted separately, so a dot never splits a mapped name.</summary>
public static class SqlIdentifiers
{
    /// <summary>Quotes one identifier with double quotes, doubling any embedded quote. Both SQLite and PostgreSQL accept
    /// this form.</summary>
    public static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";

    /// <summary>Renders <c>"schema"."table"</c>, or <c>"table"</c> when <paramref name="schema"/> is null or empty.</summary>
    /// <param name="schema">The table's schema, or null for the connection's current schema.</param>
    /// <param name="table">The table name.</param>
    /// <param name="quote">The dialect's identifier quoting; <see cref="Quote"/> when null.</param>
    public static string Table(string? schema, string table, Func<string, string>? quote = null)
    {
        quote ??= Quote;
        return string.IsNullOrEmpty(schema) ? quote(table) : quote(schema) + "." + quote(table);
    }
}
