namespace Karu.Metamodel;

/// <param name="Name">Feature folder name, e.g. catalogue.</param>
/// <param name="Qualifier">PascalCase qualifier, e.g. Catalogue.</param>
public sealed record FeatureDef(string Name, string Qualifier, IReadOnlyList<EntityDef> Entities)
{
    public FeatureDef(string name, string qualifier, IReadOnlyList<EntityDef> entities, IReadOnlyList<QueryDef> queries)
        : this(name, qualifier, entities) => Queries = queries;

    /// <summary>Named queries in declaration order.</summary>
    public IReadOnlyList<QueryDef> Queries { get; init; } = [];

    /// <summary>Commands in declaration order.</summary>
    public IReadOnlyList<CommandDef> Commands { get; init; } = [];

    /// <summary>Contracts (calculations and rules) in declaration order.</summary>
    public IReadOnlyList<ContractDef> Contracts { get; init; } = [];
}
