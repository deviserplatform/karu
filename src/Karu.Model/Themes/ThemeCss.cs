using Karu.Model.Diagnostics;

namespace Karu.Model.Themes;

/// <summary>The deterministic line grammar of theme stylesheets (design D8), with no CSS parser: <c>:root</c> and
/// <c>[data-theme="dark"]</c> blocks holding one <c>--name: value;</c> declaration per line, blank lines and standalone block
/// comments. Reused at load time and on every runtime request. Errors are collected per line, one per offending line at its first
/// offending column; an unclosed construct is reported once at its opening position and unsupported nested rules are skipped
/// without further errors, so one mistake does not cascade.</summary>
public static class ThemeCss
{
    public const string RootSelector = ":root";
    public const string DarkSelector = "[data-theme=\"dark\"]";

    // KARU608 reasons (pinned by tests).
    public const string SelectorNotAllowed = "selector is not allowed";
    public const string PropertyNotCustom = "property must be a custom property";
    public const string ExpectedDeclaration = "expected one declaration ending in ';'";
    public const string ValueNotAllowed = "value is not allowed";
    public const string BlockNotClosed = "block is not closed";
    public const string CommentNotClosed = "comment is not closed";
    public const string UnexpectedClosingBrace = "unexpected closing brace";

    /// <summary>Every reason a KARU608 message can carry.</summary>
    public static readonly IReadOnlyList<string> Reasons =
        [SelectorNotAllowed, PropertyNotCustom, ExpectedDeclaration, ValueNotAllowed, BlockNotClosed, CommentNotClosed, UnexpectedClosingBrace];

    /// <summary>The only functions a value may call (names compared case-insensitively).</summary>
    public static readonly IReadOnlyList<string> AllowedFunctions =
        ["rgb", "rgba", "hsl", "hsla", "oklab", "oklch", "lab", "lch", "color", "color-mix", "var", "calc", "min", "max", "clamp"];

    static readonly HashSet<string> Functions = new(AllowedFunctions, StringComparer.OrdinalIgnoreCase);

    /// <summary>The KARU608 message for <paramref name="reason"/>.</summary>
    public static string Message(string reason) =>
        $"theme CSS: {reason}; only custom-property declarations inside :root and [data-theme=\"dark\"] blocks are allowed";

    enum State { Outside, Block, Skip }

    /// <summary>Validates <paramref name="text"/> (a leading BOM, LF and CRLF are accepted; an empty text is valid). Returns the
    /// KARU608 errors in file order, each at <paramref name="file"/> (the model-relative stylesheet path) with one-based line and
    /// column; empty when the text is valid.</summary>
    public static IReadOnlyList<Diagnostic> Validate(string file, string text)
    {
        var errors = new List<Diagnostic>();
        void Error(int line, int col, string reason) =>
            errors.Add(new Diagnostic(file, line, col, Severity.Error, Codes.ThemeCssLine, Message(reason)));

        if (text.Length > 0 && text[0] == '\uFEFF') text = text[1..];
        var lines = text.Split('\n');

        var state = State.Outside;
        var skipReturn = State.Outside;
        var skipDepth = 0;
        int blockLine = 0, blockCol = 0;
        var inComment = false;
        int commentLine = 0, commentCol = 0;

        for (var n = 0; n < lines.Length; n++)
        {
            var ln = n + 1;
            var line = lines[n].EndsWith('\r') ? lines[n][..^1] : lines[n];

            if (state == State.Skip)
            {
                skipDepth += Count(line, '{') - Count(line, '}');
                if (skipDepth <= 0) state = skipReturn;
                continue;
            }

            var from = 0;
            if (inComment) from = -1;
            else
            {
                var ws = FirstNonSpace(line);
                if (ws < 0) continue;
                if (string.CompareOrdinal(line, ws, "/*", 0, 2) == 0)
                {
                    inComment = true;
                    commentLine = ln;
                    commentCol = ws + 1;
                    from = ws + 2;
                }
            }

            if (inComment)
            {
                var searchFrom = from < 0 ? 0 : from;
                var end = line.IndexOf("*/", searchFrom, StringComparison.Ordinal);
                var scanEnd = end < 0 ? line.Length : end;
                var nested = line.IndexOf("/*", searchFrom, scanEnd - searchFrom, StringComparison.Ordinal);
                if (nested >= 0) Error(ln, nested + 1, CommentNotClosed);
                if (end < 0) continue;
                inComment = false;
                var rest = FirstNonSpace(line, end + 2);
                if (rest >= 0)
                {
                    Error(ln, rest + 1, state == State.Block ? ExpectedDeclaration : SelectorNotAllowed);
                    EnterSkip(line[rest..], state);
                }
                continue;
            }

            var first = FirstNonSpace(line);
            switch (state)
            {
                case State.Outside:
                    if (line[first] == '}')
                    {
                        Error(ln, first + 1, UnexpectedClosingBrace);
                        break;
                    }
                    var bad = MatchSelector(line, first);
                    if (bad < 0)
                    {
                        state = State.Block;
                        blockLine = ln;
                        blockCol = first + 1;
                        break;
                    }
                    Error(ln, bad + 1, SelectorNotAllowed);
                    EnterSkip(line, State.Outside);
                    break;

                case State.Block:
                    if (line[first] == '}')
                    {
                        state = State.Outside;
                        var after = FirstNonSpace(line, first + 1);
                        if (after >= 0) Error(ln, after + 1, SelectorNotAllowed);
                        break;
                    }
                    if (line.Contains('{') && string.CompareOrdinal(line, first, "--", 0, 2) != 0)
                    {
                        Error(ln, first + 1, SelectorNotAllowed);
                        EnterSkip(line, State.Block);
                        break;
                    }
                    var (col, reason) = CheckDeclaration(line, first);
                    if (reason != null) Error(ln, col + 1, reason);
                    break;
            }

            void EnterSkip(string l, State back)
            {
                var net = Count(l, '{') - Count(l, '}');
                if (net <= 0) return;
                skipDepth = net;
                skipReturn = back;
                state = State.Skip;
            }
        }

        if (inComment) Error(commentLine, commentCol, CommentNotClosed);
        else if (state == State.Block) Error(blockLine, blockCol, BlockNotClosed);
        return errors.OrderBy(e => e.Line).ThenBy(e => e.Col).ToList();
    }

    static int Count(string s, char c)
    {
        var n = 0;
        foreach (var x in s) if (x == c) n++;
        return n;
    }

    static int FirstNonSpace(string line, int from = 0)
    {
        for (var i = from; i < line.Length; i++)
            if (line[i] is not (' ' or '\t')) return i;
        return -1;
    }

    /// <summary>-1 when the line is exactly an allowed selector opener; otherwise the zero-based index of the first offending character
    /// (the line length when the line ends too early).</summary>
    static int MatchSelector(string line, int first)
    {
        var worst = first;
        foreach (var selector in new[] { RootSelector, DarkSelector })
        {
            var matched = 0;
            while (matched < selector.Length && first + matched < line.Length && line[first + matched] == selector[matched]) matched++;
            if (matched < selector.Length)
            {
                worst = Math.Max(worst, first + matched);
                continue;
            }
            var j = first + selector.Length;
            while (j < line.Length && line[j] is ' ' or '\t') j++;
            if (j >= line.Length || line[j] != '{') { worst = Math.Max(worst, j); continue; }
            var after = FirstNonSpace(line, j + 1);
            if (after < 0) return -1;
            worst = Math.Max(worst, after);
        }
        return worst;
    }

    static bool IsNameChar(char c) => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-';

    /// <summary>Checks one line inside a block: a custom-property declaration. Returns the zero-based offending column and reason, or a null reason.</summary>
    static (int Col, string? Reason) CheckDeclaration(string line, int first)
    {
        if (string.CompareOrdinal(line, first, "--", 0, 2) != 0) return (first, PropertyNotCustom);

        var i = first + 2;
        if (i >= line.Length || !(line[i] is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or '_')) return (i, PropertyNotCustom);
        while (i < line.Length && IsNameChar(line[i])) i++;
        while (i < line.Length && line[i] is ' ' or '\t') i++;
        if (i >= line.Length) return (line.Length, ExpectedDeclaration);
        if (line[i] == ';') return (i, ExpectedDeclaration);
        if (line[i] != ':') return (i, PropertyNotCustom);

        var start = i + 1;
        var last = line.Length - 1;
        while (last >= start && line[last] is ' ' or '\t') last--;
        if (last < start) return (line.Length, ExpectedDeclaration);

        char quote = '\0';
        var quoteAt = -1;
        var parens = new List<int>();
        var terminated = false;
        for (var j = start; j <= last; j++)
        {
            var c = line[j];
            if (c == ';')
            {
                if (quote != '\0') return (j, ValueNotAllowed);
                if (j != last) return (j, ExpectedDeclaration);
                terminated = true;
                if (line.AsSpan(start, j - start).Trim(" \t").Length == 0) return (j, ValueNotAllowed);
                break;
            }
            if (c is '"' or '\'')
            {
                if (quote == '\0') { quote = c; quoteAt = j; }
                else if (quote == c) quote = '\0';
                continue;
            }
            if (c == '(')
            {
                var k = j;
                while (k > start && IsNameChar(line[k - 1])) k--;
                if (k < j)
                {
                    if (!Functions.Contains(line.Substring(k, j - k))) return (k, ValueNotAllowed);
                }
                else if (quote == '\0' && parens.Count == 0) return (j, ValueNotAllowed);
                if (quote == '\0') parens.Add(j);
                continue;
            }
            if (c == ')')
            {
                if (quote != '\0') continue;
                if (parens.Count == 0) return (j, ValueNotAllowed);
                parens.RemoveAt(parens.Count - 1);
                continue;
            }
            if (!(c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or ' ' or '\t' or '_' or '-' or '.' or ',' or '#' or '%' or '+' or '/'))
                return (j, ValueNotAllowed);
        }
        if (quote != '\0') return (quoteAt, ValueNotAllowed);
        if (parens.Count > 0) return (parens[0], ValueNotAllowed);
        if (!terminated) return (last + 1, ExpectedDeclaration);
        return (0, null);
    }
}
