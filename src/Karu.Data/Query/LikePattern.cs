namespace Karu.Data.Query;

/// <summary>
/// LIKE patterns built before the query-compiler interface (ADR-0003): wildcards in user text are data, not
/// patterns. Compilers render <c>LIKE @p ESCAPE '\'</c> with <see cref="EscapeChar"/>.
/// </summary>
public static class LikePattern
{
    public const string EscapeChar = "\\";

    /// <summary>Escapes the escape character, <c>%</c> and <c>_</c>.</summary>
    public static string Escape(string s) =>
        s.Replace(EscapeChar, EscapeChar + EscapeChar, StringComparison.Ordinal)
            .Replace("%", EscapeChar + "%", StringComparison.Ordinal)
            .Replace("_", EscapeChar + "_", StringComparison.Ordinal);

    public static string Contains(string s) => $"%{Escape(s)}%";

    public static string StartsWith(string s) => $"{Escape(s)}%";
}
