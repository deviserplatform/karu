namespace Karu.Data.Migrations;

/// <summary>
/// The review placeholder of generated migration scripts (design D10): a call <c>karu_review('&lt;reason&gt;', ...)</c>
/// that the reviewer replaces with SQL. The function does not exist in any database; <c>karu migrate</c> refuses a
/// script that still holds one.
/// </summary>
public static class ReviewPlaceholder
{
    /// <summary>The function name the generator writes, followed directly by <c>(</c>.</summary>
    public const string Name = "karu_review";

    /// <summary>
    /// The 1-based line numbers, ascending and distinct, of every <c>karu_review(</c> call in <paramref name="text"/>
    /// outside <c>--</c> comments, <c>/* */</c> comments and single-quoted literals. A match must not continue an
    /// identifier (<c>my_karu_review(</c> is not a call). Empty when there is none.
    /// </summary>
    public static IReadOnlyList<int> Find(string text)
    {
        var lines = new List<int>();
        var line = 1;
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (c == '\n') { line++; i++; }
            else if (c == '-' && At(text, i, "--"))
            {
                while (i < text.Length && text[i] != '\n') i++;
            }
            else if (c == '/' && At(text, i, "/*"))
            {
                i += 2;
                while (i < text.Length && !At(text, i, "*/"))
                {
                    if (text[i] == '\n') line++;
                    i++;
                }
                i = Math.Min(i + 2, text.Length);
            }
            else if (c == '\'')
            {
                // A doubled quote inside a literal closes and reopens it, which this loop handles the same way.
                i++;
                while (i < text.Length && text[i] != '\'')
                {
                    if (text[i] == '\n') line++;
                    i++;
                }
                i = Math.Min(i + 1, text.Length);
            }
            else if (c == Name[0] && At(text, i, Name + "(") && (i == 0 || !IsIdentifierChar(text[i - 1])))
            {
                if (lines.Count == 0 || lines[^1] != line) lines.Add(line);
                i += Name.Length + 1;
            }
            else i++;
        }
        return lines;
    }

    private static bool At(string text, int i, string token) => string.CompareOrdinal(text, i, token, 0, token.Length) == 0;

    private static bool IsIdentifierChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '$';
}
