using YamlDotNet.Core;

namespace Karu.Model.Format;

/// <summary>A comment of a model file: its 1-based line and the column of its <c>#</c>, whether it follows content on
/// its line (a trailing comment), and its text from the <c>#</c> to the end of the line, as written.</summary>
sealed record SourceComment(int Line, int Col, bool Inline, string Text);

/// <summary>Finds the comments of a YAML text (add-model-format design D3). <see cref="Karu.Shared.ModelYamlReader"/>
/// drops comments, so the formatter scans with YamlDotNet's scanner and <c>skipComments: false</c>: the same library
/// the reader uses, so a <c>#</c> inside a quoted value or a block scalar is never taken for a comment.</summary>
static class CommentScanner
{
    public static List<SourceComment> Scan(string text, IReadOnlyList<string> lines)
    {
        var found = new List<SourceComment>();
        var scanner = new Scanner(new StringReader(text), skipComments: false);
        while (scanner.MoveNext())
        {
            if (scanner.Current is not YamlDotNet.Core.Tokens.Comment comment) continue;
            var line = (int)comment.Start.Line;
            var col = (int)comment.Start.Column;
            var source = lines[line - 1];
            // The token's text has the '#' and the spaces after it removed; keep the comment byte for byte instead.
            var at = source.IndexOf('#', Math.Min(col - 1, source.Length));
            if (at < 0) at = source.IndexOf('#');
            // Trailing when anything precedes it on its line, even a lone list dash (which the token does not count).
            found.Add(new SourceComment(line, at + 1, source[..at].Trim().Length > 0, source[at..].TrimEnd()));
        }
        return found;
    }
}
