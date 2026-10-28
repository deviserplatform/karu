namespace Karu.Metamodel;

public sealed record AppModel(string Name, string Label, IReadOnlyList<FeatureDef> Features, DataSourceDef DataSource)
{
    public IEnumerable<EntityDef> Entities => Features.SelectMany(f => f.Entities);

    public EntityDef? FindEntity(string qualifiedName) =>
        Entities.FirstOrDefault(e => e.QualifiedName == qualifiedName);
}
