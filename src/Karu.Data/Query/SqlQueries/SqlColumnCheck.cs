using System.Data;
using System.Data.Common;
using System.Text.RegularExpressions;
using Dapper;
using Karu.Data.Dialect;
using Karu.Metamodel;

namespace Karu.Data.Query.SqlQueries;

/// <summary>One problem the startup check found: the query, its file path (relative to the model root), the line in the
/// file when the database reported a position, and the message.</summary>
public sealed record SqlColumnProblem(SqlQueryDef Query, string File, int? Line, string Message);

/// <summary>
/// Prepares every sql query's file of the active dialect, without running it, and compares the result column names with
/// the declared columns (design D10, D1.9). The statement is prepared with <see cref="CommandBehavior.SchemaOnly"/> and every
/// parameter bound as a typed NULL, in a read-only session.
/// </summary>
public static partial class SqlColumnCheck
{
    public static IReadOnlyList<SqlColumnProblem> Check(IDialectProvider provider, AppModel model)
    {
        var problems = new List<SqlColumnProblem>();
        foreach (var query in model.SqlQueries)
        {
            if (!query.Files.TryGetValue(provider.Name, out var file))
            {
                problems.Add(new(query, $"{query.File}.{provider.Name}.sql", null,
                    $"the query has no file for dialect '{provider.Name}'"));
                continue;
            }
            var problem = CheckOne(provider, query, file);
            if (problem is not null) problems.Add(problem);
        }
        return problems;
    }

    private static SqlColumnProblem? CheckOne(IDialectProvider provider, SqlQueryDef query, SqlFileDef file)
    {
        List<string> names;
        try
        {
            using var session = provider.OpenReadOnlySession();
            var prepared = provider.PrepareResultColumns(session, file.Text);
            if (prepared is not null) names = [.. prepared];
            else
            {
                var arguments = new DynamicParameters();
                foreach (var p in query.Params)
                    arguments.Add(p.Name, null, provider.Values.ParameterType(p.Field.Type));
                using var reader = session.Connection.ExecuteReader(
                    new CommandDefinition(file.Text, arguments, session.Transaction, commandTimeout: SqlQueryService.CommandTimeoutSeconds),
                    CommandBehavior.SchemaOnly);
                names = [.. Enumerable.Range(0, reader.FieldCount).Select(reader.GetName)];
            }
        }
        catch (DbException ex)
        {
            return new(query, file.Path, LineOf(ex, file.Text, query),
                $"the database cannot prepare {file.Path}: {DatabaseMessage(ex)}");
        }

        var declared = query.Columns.Select(c => c.Name).ToList();
        var missing = declared.Where(d => !names.Contains(d, StringComparer.Ordinal)).ToList();
        var undeclared = names.Where(n => !declared.Contains(n, StringComparer.Ordinal)).Distinct(StringComparer.Ordinal).ToList();
        if (missing.Count == 0 && undeclared.Count == 0) return null;

        var parts = new List<string>();
        if (missing.Count > 0) parts.Add("missing " + Quote(missing));
        if (undeclared.Count > 0) parts.Add("undeclared " + Quote(undeclared));
        var message = $"{file.Path} returns different columns than declared: {string.Join("; ", parts)}";

        var hints = new List<string>();
        var stillMissing = new List<string>(missing);
        var unnamed = new List<string>();
        foreach (var name in undeclared)
        {
            var folded = stillMissing.FirstOrDefault(m => string.Equals(m, name, StringComparison.OrdinalIgnoreCase));
            if (folded is not null)
            {
                stillMissing.Remove(folded);
                hints.Add(provider.Name == "postgresql"
                    ? $"'{name}' differs from '{folded}' only in case; PostgreSQL folds unquoted names to lower case; write AS \"{folded}\""
                    : $"'{name}' differs from '{folded}' only in case; write AS {folded}");
            }
            else if (provider.Name == "sqlite" && !PlainName().IsMatch(name)) unnamed.Add(name);
        }
        for (var i = 0; i < unnamed.Count; i++)
        {
            var target = unnamed.Count == stillMissing.Count ? stillMissing[i] : "<column>";
            hints.Add($"'{unnamed[i]}' is an expression without a name; add AS {target}");
        }
        if (hints.Count > 0) message += " (" + string.Join("; ", hints) + ")";
        return new(query, file.Path, null, message);
    }

    private static string Quote(IEnumerable<string> names) => string.Join(", ", names.Select(n => $"'{n}'"));

    private static string DatabaseMessage(DbException ex) => ex.GetType().GetProperty("MessageText")?.GetValue(ex) as string ?? ex.Message;

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex PlainName();

    // Only the PostgreSQL error carries a position; Npgsql is referenced by name through the exception's property so that
    // Karu.Data keeps no driver reference. A SQL Server error carries the line itself (SqlException.LineNumber, read the same way):
    // the file text is sent unchanged, so it is the file's line.
    private static int? LineOf(DbException ex, string text, SqlQueryDef query)
    {
        if (ex.GetType().Name == "SqlException")
            return ex.GetType().GetProperty("LineNumber")?.GetValue(ex) is int line && line >= 1 ? line : null;
        if (ex.GetType().Name != "PostgresException") return null;
        if (ex.GetType().GetProperty("Position")?.GetValue(ex) is not int position || position < 1) return null;
        return LineAtServerPosition(text, position, query.Params.Select(p => p.Name).ToHashSet(StringComparer.Ordinal));
    }

    /// <summary>
    /// The 1-based line of the 1-based character <paramref name="position"/> that PostgreSQL reports in the statement
    /// Npgsql sent, which is the file text with every <c>@name</c> of a parameter outside strings, quoted names and
    /// comments replaced by <c>$n</c> (<c>$1</c> .. <c>$9</c> is two characters, <c>$10</c> three).
    /// </summary>
    internal static int LineAtServerPosition(string text, int position, ISet<string> parameters)
    {
        var order = new List<string>();
        var sent = 0; // characters of the sent statement consumed so far
        var line = 1;
        var i = 0;
        while (i < text.Length)
        {
            if (sent >= position - 1) break;
            var c = text[i];
            if (c == '\'' || c == '"') { Skip(c); continue; }
            if (c == '-' && i + 1 < text.Length && text[i + 1] == '-') { while (i < text.Length && text[i] != '\n') Advance(); continue; }
            if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
            {
                Advance(); Advance();
                while (i < text.Length && !(text[i] == '*' && i + 1 < text.Length && text[i + 1] == '/')) Advance();
                if (i < text.Length) { Advance(); Advance(); }
                continue;
            }
            if (c == '@' && i + 1 < text.Length && (char.IsLetter(text[i + 1]) || text[i + 1] == '_'))
            {
                var j = i + 1;
                while (j < text.Length && (char.IsLetterOrDigit(text[j]) || text[j] == '_')) j++;
                var name = text[(i + 1)..j];
                if (parameters.Contains(name))
                {
                    if (!order.Contains(name)) order.Add(name);
                    sent += 1 + (order.IndexOf(name) + 1).ToString().Length;
                    i = j;
                    continue;
                }
            }
            Advance();
        }
        return line;

        void Advance()
        {
            if (text[i] == '\n') line++;
            i++;
            sent++;
        }

        void Skip(char quote)
        {
            Advance();
            while (i < text.Length && text[i] != quote) Advance();
            if (i < text.Length) Advance();
        }
    }
}
