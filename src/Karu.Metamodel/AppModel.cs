namespace Karu.Metamodel;

/// <summary>The application metamodel. <see cref="DataSource"/> is the data source named default;
/// <see cref="DataSources"/> lists every declared data source in declaration order.</summary>
public sealed record AppModel(string Name, string Label, IReadOnlyList<FeatureDef> Features, DataSourceDef DataSource)
{
    /// <summary>Builds a model from every declared data source; <see cref="DataSource"/> becomes the one named default.</summary>
    public AppModel(string name, string label, IReadOnlyList<FeatureDef> features, IReadOnlyList<DataSourceDef> dataSources)
        : this(name, label, features, dataSources.FirstOrDefault(d => d.Name == "default")
            ?? throw new ArgumentException("the data sources must include one named 'default'", nameof(dataSources)))
    {
        DataSources = dataSources;
    }

    /// <summary>Every declared data source in declaration order; just <see cref="DataSource"/> when built from one.</summary>
    public IReadOnlyList<DataSourceDef> DataSources { get; init; } = [DataSource];

    public IEnumerable<EntityDef> Entities => Features.SelectMany(f => f.Entities);

    public IEnumerable<QueryDef> Queries => Features.SelectMany(f => f.Queries);

    public EntityDef? FindEntity(string qualifiedName) =>
        Entities.FirstOrDefault(e => e.QualifiedName == qualifiedName);

    /// <summary>A named query by feature folder name (e.g. catalogue) and query name (e.g. AllProducts).</summary>
    public QueryDef? FindQuery(string feature, string name) =>
        Features.FirstOrDefault(f => f.Name == feature)?.Queries.FirstOrDefault(q => q.Name == name);
}
