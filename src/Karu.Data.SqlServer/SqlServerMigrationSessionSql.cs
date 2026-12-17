using System.Text;
using System.Text.RegularExpressions;
using Karu.Data.Dialect;

namespace Karu.Data.SqlServer;

/// <summary>Design D14: nothing to run around a script; constraints are enforced immediately and DDL is transactional.
/// <see cref="Batches"/> splits a script at each line holding only <c>GO</c>.</summary>
public sealed partial class SqlServerMigrationSessionSql : IMigrationSessionSql
{
    public string? BeforeScript => null;
    public string? ForeignKeyCheck => null;
    public string? AfterScript => null;

    [GeneratedRegex(@"^\s*GO\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GoLine();

    [GeneratedRegex(@"^\s*GO\s+\d+\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GoCountLine();

    /// <summary>The batches of <paramref name="script"/>, empty ones dropped. A <c>GO</c> line inside a <c>'...'</c> string,
    /// a <c>"..."</c> or <c>[...]</c> identifier, or a <c>--</c> or nested <c>/* */</c> comment does not split.</summary>
    /// <exception cref="MigrationScriptException">A line <c>GO &lt;n&gt;</c> outside them.</exception>
    public IReadOnlyList<string> Batches(string script)
    {
        var batches = new List<string>();
        var current = new StringBuilder();
        var i = 0;
        var line = 1;
        var atLineStart = true;
        while (i < script.Length)
        {
            if (atLineStart)
            {
                var end = script.IndexOf('\n', i);
                var text = end < 0 ? script[i..] : script[i..end];
                if (GoLine().IsMatch(text))
                {
                    Flush();
                    i = end < 0 ? script.Length : end + 1;
                    line++;
                    continue;
                }
                if (GoCountLine().IsMatch(text))
                    throw new MigrationScriptException(line, "GO with a count is not supported; repeat the statement or remove the count.");
                atLineStart = false;
            }
            var c = script[i];
            if (c == '\'' || c == '"' || c == '[')
            {
                var close = c == '[' ? ']' : c;
                current.Append(c);
                i++;
                while (i < script.Length)
                {
                    var d = script[i];
                    if (d == '\n') line++;
                    current.Append(d);
                    i++;
                    if (d != close) continue;
                    if (i < script.Length && script[i] == close) { current.Append(close); i++; continue; }
                    break;
                }
            }
            else if (c == '-' && i + 1 < script.Length && script[i + 1] == '-')
            {
                while (i < script.Length && script[i] != '\n') current.Append(script[i++]);
            }
            else if (c == '/' && i + 1 < script.Length && script[i + 1] == '*')
            {
                var depth = 0;
                while (i < script.Length)
                {
                    if (script[i] == '/' && i + 1 < script.Length && script[i + 1] == '*') { depth++; current.Append("/*"); i += 2; }
                    else if (script[i] == '*' && i + 1 < script.Length && script[i + 1] == '/') { depth--; current.Append("*/"); i += 2; if (depth == 0) break; }
                    else { if (script[i] == '\n') line++; current.Append(script[i++]); }
                }
            }
            else
            {
                if (c == '\n') { line++; atLineStart = true; }
                current.Append(c);
                i++;
            }
        }
        Flush();
        return batches;

        void Flush()
        {
            if (current.ToString() is var batch && !string.IsNullOrWhiteSpace(batch)) batches.Add(batch);
            current.Clear();
        }
    }
}
