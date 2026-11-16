using Karu.Metamodel;

namespace Karu.Data.Query;

/// <summary>Raw list parameters as received; null means not supplied. Validation happens in QueryResolver.</summary>
public sealed record ListRequest(string? Page = null, string? Size = null, string? Sort = null, string? Dir = null)
{
    /// <summary>Raw user filters <c>&lt;path&gt;:&lt;op&gt;:&lt;value&gt;</c> (every <c>f</c> value, in order); empty by
    /// default. Only <see cref="QueryResolver.NamedQuery"/> reads them (design D7).</summary>
    public IReadOnlyList<string> Filters { get; init; } = [];

    /// <summary>The paths a filter may name (a list page's <c>userFilters</c>). Null, the default, means the caller
    /// offers no filters, so any entry of <see cref="Filters"/> is a <c>filterNotAllowed</c> error.</summary>
    public IReadOnlyList<string>? AllowedFilters { get; init; }

    /// <summary>The condition of the list page's selected view (add-views design D7), already validated at load;
    /// null, the default, means no view. Only <see cref="QueryResolver.NamedQuery"/> reads it: it is ANDed after the
    /// query's <c>where</c> and before <see cref="Filters"/>, so a view only narrows.</summary>
    public ConditionDef? View { get; init; }

    /// <summary>Raw query parameters <c>p.&lt;name&gt;</c> as received, keyed by name without the <c>p.</c> prefix, each
    /// with every value given (add-sql-queries design D9); empty by default. <see cref="QueryResolver.NamedQuery"/>
    /// parses them with <see cref="QueryParams.Parse"/>.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Params { get; init; } =
        new Dictionary<string, IReadOnlyList<string>>();
}

/// <summary>An invalid request parameter; <see cref="Parameter"/> names it.</summary>
public sealed record QueryError(string Parameter, string Code, string Message);

public sealed record QueryResolution(ResolvedQuery? Query, int Page, int Size, IReadOnlyList<QueryError> Errors)
{
    public bool IsValid => Errors.Count == 0;
}
