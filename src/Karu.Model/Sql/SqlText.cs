namespace Karu.Model.Sql;

/// <summary>An identifier token: unquoted words are lower-cased, quoted ones (<c>"..."</c>, <c>""</c> unescaped) are
/// kept as written. Line and column are 1-based.</summary>
public sealed record SqlWord(string Name, bool Quoted, int Line, int Col);

/// <summary>An <c>@name</c> token (<see cref="Name"/> without the <c>@</c>).</summary>
public sealed record SqlParameterRef(string Name, int Line, int Col);

/// <summary>A statement: the position and text of its first token. <see cref="FirstWord"/> is the lower-cased word when
/// the statement starts with an unquoted word, else the first character (<c>(</c>, <c>'</c>, <c>"</c>, ...).</summary>
public sealed record SqlStatement(string FirstWord, int Line, int Col);

/// <summary>What <see cref="SqlText.Scan"/> found: statements split at <c>;</c>, every <c>@name</c> and every identifier
/// token, in file order.</summary>
public sealed record SqlScan(
    IReadOnlyList<SqlStatement> Statements,
    IReadOnlyList<SqlParameterRef> Parameters,
    IReadOnlyList<SqlWord> Identifiers);

/// <summary>Lexical scan of one SQL text (design D7); no grammar. Skipped: <c>-- ...</c> and <c>/* ... */</c> comments,
/// <c>'...'</c> strings (<c>''</c> escapes), <c>$tag$...$tag$</c> dollar quotes. <c>"..."</c> is an identifier token.
/// <c>[...]</c> is not special. An <c>@</c> followed by a letter and not preceded by an identifier character or
/// <c>@</c> starts a parameter, so <c>@@</c> and <c>@&gt;</c> are skipped. An empty statement (after the last
/// <c>;</c>) is not counted. Lines count <c>\n</c>; <c>\r</c> is whitespace.</summary>
public static class SqlText
{
    static bool IsStart(char c) => char.IsLetter(c) || c == '_';
    static bool IsPart(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '$';

    public static SqlScan Scan(string text)
    {
        var statements = new List<SqlStatement>();
        var parameters = new List<SqlParameterRef>();
        var words = new List<SqlWord>();
        int i = 0, line = 1, col = 1;
        var inStatement = false;

        void Adv(int n)
        {
            for (var k = 0; k < n && i < text.Length; k++)
            {
                if (text[i] == '\n') { line++; col = 1; } else col++;
                i++;
            }
        }
        void Begin(string first, int l, int c)
        {
            if (inStatement) return;
            inStatement = true;
            statements.Add(new SqlStatement(first, l, c));
        }
        char At(int k) => k < text.Length ? text[k] : '\0';

        while (i < text.Length)
        {
            var c = text[i];
            var (l, cl) = (line, col);
            if (c == '\n' || c == '\r' || char.IsWhiteSpace(c)) { Adv(1); continue; }
            if (c == '-' && At(i + 1) == '-')
            {
                while (i < text.Length && text[i] != '\n') Adv(1);
                continue;
            }
            if (c == '/' && At(i + 1) == '*')
            {
                var end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                Adv(end < 0 ? text.Length - i : end + 2 - i);
                continue;
            }
            if (c == ';') { inStatement = false; Adv(1); continue; }
            if (c == '\'')
            {
                Begin("'", l, cl);
                Adv(1);
                while (i < text.Length)
                {
                    if (text[i] == '\'')
                    {
                        if (At(i + 1) == '\'') { Adv(2); continue; }
                        Adv(1);
                        break;
                    }
                    Adv(1);
                }
                continue;
            }
            if (c == '"')
            {
                Begin("\"", l, cl);
                Adv(1);
                var name = new System.Text.StringBuilder();
                while (i < text.Length)
                {
                    if (text[i] == '"')
                    {
                        if (At(i + 1) == '"') { name.Append('"'); Adv(2); continue; }
                        Adv(1);
                        break;
                    }
                    name.Append(text[i]);
                    Adv(1);
                }
                words.Add(new SqlWord(name.ToString(), true, l, cl));
                continue;
            }
            if (c == '$')
            {
                var j = i + 1;
                if (j < text.Length && IsStart(text[j]))
                    while (j < text.Length && IsPart(text[j]) && text[j] != '$') j++;
                if (At(j) == '$')
                {
                    var tag = text[i..(j + 1)];
                    Begin("$", l, cl);
                    var end = text.IndexOf(tag, j + 1, StringComparison.Ordinal);
                    Adv(end < 0 ? text.Length - i : end + tag.Length - i);
                    continue;
                }
                Begin("$", l, cl);
                Adv(1);
                continue;
            }
            if (c == '@' && IsStart(At(i + 1)) && char.IsLetter(At(i + 1)))
            {
                var prev = i > 0 ? text[i - 1] : ' ';
                if (!IsPart(prev) && prev != '@')
                {
                    var j = i + 1;
                    while (j < text.Length && IsPart(text[j]) && text[j] != '$') j++;
                    Begin("@", l, cl);
                    parameters.Add(new SqlParameterRef(text[(i + 1)..j], l, cl));
                    Adv(j - i);
                    continue;
                }
                // `a@b` or `@@x`: skipped with the name that follows, which is no identifier
                var k = i + 1;
                while (k < text.Length && IsPart(text[k]) && text[k] != '$') k++;
                Begin("@", l, cl);
                Adv(k - i);
                continue;
            }
            if (IsStart(c))
            {
                var j = i;
                while (j < text.Length && IsPart(text[j])) j++;
                var word = text[i..j].ToLowerInvariant();
                Begin(word, l, cl);
                words.Add(new SqlWord(word, false, l, cl));
                Adv(j - i);
                continue;
            }
            if (char.IsDigit(c))
            {
                var j = i;
                while (j < text.Length && IsPart(text[j])) j++;
                Begin(text[i].ToString(), l, cl);
                Adv(j - i);
                continue;
            }
            Begin(c.ToString(), l, cl);
            Adv(1);
        }
        return new SqlScan(statements, parameters, words);
    }
}
