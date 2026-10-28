namespace Karu.Data.Query;

/// <summary>Raw list parameters as received; null means not supplied. Validation happens in QueryResolver.</summary>
public sealed record ListRequest(string? Page = null, string? Size = null, string? Sort = null, string? Dir = null);

/// <summary>An invalid request parameter; <see cref="Parameter"/> names it.</summary>
public sealed record QueryError(string Parameter, string Code, string Message);

public sealed record QueryResolution(ResolvedQuery? Query, int Page, int Size, IReadOnlyList<QueryError> Errors)
{
    public bool IsValid => Errors.Count == 0;
}
