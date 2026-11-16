using Karu.Metamodel;

namespace Karu.Data.Query.SqlQueries;

/// <summary>
/// A sql query failed in the database or one of its result values could not be converted (design D10). The message
/// is the one the API answers (<c>Query &lt;Feature&gt;.&lt;Query&gt; failed.</c>); the database's own message is
/// <see cref="Exception.InnerException"/>, for the log only.
/// </summary>
public sealed class SqlQueryFailedException(SqlQueryDef query, string? column, Exception inner)
    : Exception($"Query {query.QualifiedName} failed.", inner)
{
    public SqlQueryDef Query { get; } = query;

    /// <summary>The declared column whose value or name was the problem, or null when the whole statement failed.</summary>
    public string? Column { get; } = column;
}
