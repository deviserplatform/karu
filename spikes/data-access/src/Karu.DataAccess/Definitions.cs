namespace Karu.DataAccess;

// ---------- Structured conditions (ADR-0002): field, operator, value; all, any, not ----------

public abstract record Condition;
/// <summary>Op is kept as the raw string from YAML/HTTP; it is validated against the fixed set during resolution.</summary>
public sealed record Compare(string Field, string Op, object? Value) : Condition;
public sealed record All(IReadOnlyList<Condition> Items) : Condition
{
    public All(params Condition[] items) : this((IReadOnlyList<Condition>)items) { }
}
public sealed record Any(IReadOnlyList<Condition> Items) : Condition
{
    public Any(params Condition[] items) : this((IReadOnlyList<Condition>)items) { }
}
public sealed record Not(Condition Inner) : Condition;

/// <summary>A value that refers to a declared query parameter instead of a literal.</summary>
public sealed record ParamRef(string Name);

public enum Op { Eq, Ne, Lt, Le, Gt, Ge, In, Contains, StartsWith, IsNull }

public static class Operators
{
    // The fixed operator set. Anything else is rejected before SQL is built.
    public static readonly IReadOnlyDictionary<string, Op> ByName = new Dictionary<string, Op>(StringComparer.Ordinal)
    {
        ["eq"] = Op.Eq, ["ne"] = Op.Ne, ["lt"] = Op.Lt, ["le"] = Op.Le, ["gt"] = Op.Gt, ["ge"] = Op.Ge,
        ["in"] = Op.In, ["contains"] = Op.Contains, ["startsWith"] = Op.StartsWith, ["isNull"] = Op.IsNull,
    };
}

// ---------- Query definitions ----------

public sealed record SortSpec(string Field, bool Descending = false);

/// <summary>A YAML-declared query (compiled by the query compiler).</summary>
public sealed record QueryDefinition(
    string Name,
    string From,
    IReadOnlyList<string> Fields,
    Condition? Where = null,
    IReadOnlyList<SortSpec>? OrderBy = null,
    IReadOnlyDictionary<string, FieldType>? Parameters = null,
    // In the real model this allow-list comes from the grid's userFilters in the UI model.
    IReadOnlyList<string>? UserFilters = null);

/// <summary>A developer-written .sql query with declared parameters and result columns.</summary>
public sealed record SqlFileQueryDefinition(
    string Name,
    string SqlText,
    IReadOnlyDictionary<string, FieldType> Parameters,
    IReadOnlyDictionary<string, FieldType> Columns);

public sealed record RequestContext(string User, IReadOnlySet<string> Roles, IReadOnlyDictionary<string, string> Claims)
{
    public static RequestContext System { get; } =
        new("system", new HashSet<string> { "System" }, new Dictionary<string, string>());
}

/// <summary>A request to run a query: definition plus runtime inputs from the caller (grid, API).</summary>
public sealed record QueryRequest(
    QueryDefinition Definition,
    RequestContext Context,
    IReadOnlyDictionary<string, object?>? Parameters = null,
    IReadOnlyList<Compare>? UserFilters = null,
    IReadOnlyList<SortSpec>? Sort = null,
    int? Page = null,
    int? PageSize = null,
    bool IncludeTotal = false);

public sealed class QueryValidationException : Exception
{
    public QueryValidationException(string message) : base(message) { }
}

public sealed class RowConversionException : Exception
{
    public RowConversionException(string message, Exception? inner = null) : base(message, inner) { }
}
