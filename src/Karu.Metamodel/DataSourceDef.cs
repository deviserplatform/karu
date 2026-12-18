namespace Karu.Metamodel;

/// <summary>A named data source from infra/datasources.yaml.</summary>
/// <param name="Name">Data source name, e.g. default or postgres.</param>
/// <param name="Dialect">sqlite, postgresql or sqlserver.</param>
/// <param name="File">sqlite: database file path relative to the model root; null otherwise.</param>
/// <param name="ConnectionEnv">postgresql and sqlserver: name of the environment variable holding the connection string; null otherwise.</param>
/// <param name="PlatformSchema">postgresql and sqlserver: schema that holds the platform tables and journals; null keeps them in the connection's current schema.</param>
/// <param name="ReadOnlyConnectionEnv">sqlserver: name of the environment variable holding the connection string of a login that can only read; required when the model has sql queries; null otherwise. Not serialized when null, so a model without it keeps its metamodel JSON.</param>
public sealed record DataSourceDef(string Name, string Dialect, string? File, string? ConnectionEnv = null, string? PlatformSchema = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? ReadOnlyConnectionEnv = null);
