namespace Karu.Data.Query;

/// <summary>
/// A query needs more bound values in one statement than the database accepts (SQL Server: 2,100). Thrown by the query
/// compiler before anything runs; the runtime maps it to 422 <c>tooManyValues</c>.
/// </summary>
public sealed class TooManyValuesException(int needed, int limit) : Exception(
    $"This request needs {needed} values in one database statement, but SQL Server accepts at most {limit}; send fewer records or values at once.")
{
    public int Needed { get; } = needed;
    public int Limit { get; } = limit;
}
