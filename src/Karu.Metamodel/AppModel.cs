namespace Karu.Metamodel;

public sealed record AppModel(string Name, string Label, IReadOnlyList<FeatureDef> Features, DataSourceDef DataSource)
{
    public IEnumerable<EntityDef> Entities => Features.SelectMany(f => f.Entities);

    public IEnumerable<QueryDef> Queries => Features.SelectMany(f => f.Queries);

    public EntityDef? FindEntity(string qualifiedName) =>
        Entities.FirstOrDefault(e => e.QualifiedName == qualifiedName);

    /// <summary>A named query by feature folder name (e.g. catalogue) and query name (e.g. AllProducts).</summary>
    public QueryDef? FindQuery(string feature, string name) =>
        Features.FirstOrDefault(f => f.Name == feature)?.Queries.FirstOrDefault(q => q.Name == name);
}
