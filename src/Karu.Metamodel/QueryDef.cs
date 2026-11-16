namespace Karu.Metamodel;

/// <summary>One <c>orderBy</c> item: a field path (e.g. brand.name) and its direction.</summary>
public sealed record OrderDef(string Path, bool Descending = false);

/// <summary>A named, read-only query of a feature.</summary>
/// <param name="Name">Query name, e.g. ActiveProducts.</param>
/// <param name="Feature">Feature folder name, e.g. catalogue.</param>
/// <param name="From">Qualified name of the source entity, e.g. Catalogue.Product.</param>
/// <param name="Select">Selected field paths in declaration order, e.g. name, brand.name.</param>
/// <param name="Where">The condition, or null when the query has no <c>where</c>.</param>
/// <param name="OrderBy">Sort items in declaration order; empty when the query has no <c>orderBy</c>.</param>
public sealed record QueryDef(
    string Name, string Feature, string From, IReadOnlyList<string> Select, ConditionDef? Where, IReadOnlyList<OrderDef> OrderBy)
{
    /// <summary>Declared parameters in declaration order; empty for a query without <c>params</c>.</summary>
    public IReadOnlyList<QueryParamDef> Params { get; init; } = [];

    public string QualifiedName => $"{Naming.PascalCase(Feature)}.{Name}";

    /// <summary>A parameter by name, or null.</summary>
    public QueryParamDef? FindParam(string name) => Params.FirstOrDefault(p => p.Name == name);
}
