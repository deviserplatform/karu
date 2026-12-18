using Karu.Data.Dialect;
using Karu.Data.PostgreSql;
using Karu.Data.SqlServer;
using Karu.Data.Sqlite;
using Karu.Metamodel;
using ModelLimits = Karu.Model.DialectLimits;

namespace Karu.Data.Providers;

/// <summary>The selected data source with its provider. Disposing it disposes the provider (PostgreSQL and SQL Server pools).</summary>
/// <param name="Def">The declaration from infra/datasources.yaml.</param>
/// <param name="Provider">Provider connected to the data source (SQLite file, or PostgreSQL or SQL Server connection string).</param>
/// <param name="DatabaseFile">sqlite: full path of the database file; null for postgresql and sqlserver.</param>
public sealed record ActiveDataSource(DataSourceDef Def, IDialectProvider Provider, string? DatabaseFile) : IDisposable
{
    public string Name => Def.Name;

    public string Dialect => Provider.Name;

    /// <summary>The dialect's script folder: &lt;modelRoot&gt;/migrations/&lt;dialect&gt;.</summary>
    public string DialectDir(string modelRoot) => Path.Combine(Path.GetFullPath(modelRoot), "migrations", Provider.Name);

    public void Dispose() => (Provider as IDisposable)?.Dispose();
}

public enum DataSourceErrorKind
{
    /// <summary>The name is not declared in infra/datasources.yaml (CLI exit 1, runtime exit 2).</summary>
    UnknownName,
    /// <summary>The postgresql or sqlserver data source's <c>connectionEnv</c> variable is unset or blank (CLI exit 1, runtime exit 2).</summary>
    ConnectionVariableUnset,
    /// <summary>The variable holds text the driver does not accept as a connection string (CLI exit 1, runtime exit 2).</summary>
    InvalidConnectionString,
    /// <summary><c>--database</c> / KARU_DATABASE given for a non-sqlite data source: a usage error (CLI and runtime exit 2).</summary>
    DatabaseOptionNotSqlite,
    /// <summary>A dialect this build has no provider for (the loader normally rejects it first; CLI exit 1, runtime exit 2).</summary>
    UnsupportedDialect,
}

/// <summary>Why no data source was selected. <see cref="Message"/> never contains a connection string.</summary>
public sealed record DataSourceError(DataSourceErrorKind Kind, string Message)
{
    /// <summary>True for option misuse (CLI exit 2); false for configuration errors (CLI exit 1). The runtime exits 2 for both.</summary>
    public bool IsUsageError => Kind == DataSourceErrorKind.DatabaseOptionNotSqlite;
}

/// <summary>Exactly one of <see cref="Active"/> and <see cref="Error"/> is set.</summary>
public sealed record DataSourceSelection(ActiveDataSource? Active, DataSourceError? Error)
{
    public bool Succeeded => Active is not null;
}

/// <summary>
/// Design D6: the one place that maps a dialect name to a provider. Selects the data source a process serves
/// (one per process, ADR-0021) and builds DDL-only probes for <c>karu migrations add</c>.
/// </summary>
public static class DataSources
{
    /// <summary>Environment variable naming the data source when no explicit name is given.</summary>
    public const string SelectionVariable = "KARU_DATASOURCE";

    /// <summary>The data source used when neither a name nor <see cref="SelectionVariable"/> is given.</summary>
    public const string DefaultName = "default";

    /// <summary>The supported dialect names in order: sqlite, postgresql, sqlserver.</summary>
    public static IReadOnlyList<string> Dialects { get; } =
        [SqliteProvider.DialectName, PostgreSqlProvider.DialectName, SqlServerProvider.DialectName];

    /// <summary>The model limits of every supported dialect, from the providers (sqlite 15, postgresql 28, sqlserver 28
    /// with its 1,700-byte index and 900-byte primary keys).</summary>
    public static IReadOnlyList<ModelLimits> Known { get; } =
        [.. Dialects.Select(d => Probe(d)).Select(p => new ModelLimits(p.Name, p.Limits.MaxDecimalPrecision, p.Limits.MaxIndexKeyBytes, p.Limits.MaxPrimaryKeyBytes))];

    /// <summary>
    /// A provider for rendering DDL and SQL only: SQLite on <c>:memory:</c>; PostgreSQL and SQL Server without a
    /// connection string, whose <c>Connections.Open()</c> throws <see cref="InvalidOperationException"/>.
    /// </summary>
    /// <exception cref="ArgumentException">The dialect is not supported.</exception>
    public static IDialectProvider Probe(string dialect) => dialect switch
    {
        SqliteProvider.DialectName => new SqliteProvider(":memory:"),
        PostgreSqlProvider.DialectName => new PostgreSqlProvider(null),
        SqlServerProvider.DialectName => new SqlServerProvider(null),
        _ => throw new ArgumentException(UnsupportedDialectMessage(dialect), nameof(dialect)),
    };

    /// <summary>One probe per dialect declared in the model, in declaration order, each dialect once.</summary>
    public static IReadOnlyList<IDialectProvider> Probes(AppModel model) =>
        [.. model.DataSources.Select(d => d.Dialect).Distinct(StringComparer.Ordinal).Select(Probe)];

    /// <summary>
    /// Selects the data source: <paramref name="name"/>, else the <see cref="SelectionVariable"/> variable (read through
    /// <paramref name="env"/>), else <see cref="DefaultName"/>; blank values count as unset. SQLite: the file is
    /// <paramref name="databaseOverride"/> (resolved against the current directory) or the declared <c>file</c>
    /// resolved against <paramref name="modelRoot"/> (<c>data/app.db</c> when absent). PostgreSQL and SQL Server: the
    /// connection string is read from the declared <c>connectionEnv</c> variable; <paramref name="databaseOverride"/> is refused.
    /// </summary>
    /// <param name="env">Environment lookup; null reads the process environment.</param>
    /// <param name="readOnlySession">Only the runtime passes it, when the model has sql queries. For a SQL Server data source it
    /// also reads the <c>readOnlyConnectionEnv</c> variable and gives the provider a read-only login; other dialects ignore it.</param>
    public static DataSourceSelection Select(AppModel model, string modelRoot, string? name, string? databaseOverride,
        Func<string, string?>? env = null, bool readOnlySession = false)
    {
        env ??= Environment.GetEnvironmentVariable;
        var selected = Nonempty(name) ?? Nonempty(env(SelectionVariable)) ?? DefaultName;
        var def = model.DataSources.FirstOrDefault(d => d.Name == selected);
        if (def is null)
            return Fail(DataSourceErrorKind.UnknownName,
                $"data source '{selected}' is not declared; declared data sources: {string.Join(", ", model.DataSources.Select(d => d.Name))}");

        switch (def.Dialect)
        {
            case SqliteProvider.DialectName:
            {
                var file = Path.GetFullPath(Nonempty(databaseOverride)
                    ?? Path.Combine(Path.GetFullPath(modelRoot), def.File ?? "data/app.db"));
                return new(new ActiveDataSource(def, new SqliteProvider(file), file), null);
            }
            case PostgreSqlProvider.DialectName:
                return SelectServer(def, databaseOverride, env, (cs, schema, _) => new PostgreSqlProvider(cs, schema));
            case SqlServerProvider.DialectName:
                return SelectServer(def, databaseOverride, env, (cs, schema, ro) => new SqlServerProvider(cs, schema, ro), readOnlySession);
            default:
                return Fail(DataSourceErrorKind.UnsupportedDialect, UnsupportedDialectMessage(def.Dialect));
        }
    }

    /// <summary>The postgresql and sqlserver data sources: the connection string comes from <c>connectionEnv</c>,
    /// <c>--database</c> is refused, and the driver's <see cref="ArgumentException"/> becomes InvalidConnectionString.</summary>
    private static DataSourceSelection SelectServer(DataSourceDef def, string? databaseOverride, Func<string, string?> env,
        Func<string, string?, string?, IDialectProvider> create, bool readOnlySession = false)
    {
        if (Nonempty(databaseOverride) is not null)
            return Fail(DataSourceErrorKind.DatabaseOptionNotSqlite,
                $"--database applies only to sqlite data sources; data source '{def.Name}' is {def.Dialect}");
        var variable = def.ConnectionEnv ?? "";
        if (Nonempty(variable.Length == 0 ? null : env(variable)) is not { } connectionString)
            return Fail(DataSourceErrorKind.ConnectionVariableUnset,
                $"environment variable {variable} for data source '{def.Name}' is not set");
        string? readOnlyString = null;
        var readOnlyVariable = def.ReadOnlyConnectionEnv ?? "";
        if (readOnlySession)
        {
            if (Nonempty(readOnlyVariable.Length == 0 ? null : env(readOnlyVariable)) is not { } readOnlyValue)
                return Fail(DataSourceErrorKind.ConnectionVariableUnset, readOnlyVariable.Length == 0
                    ? $"data source '{def.Name}' does not declare readOnlyConnectionEnv"
                    : $"environment variable {readOnlyVariable} for data source '{def.Name}' is not set");
            readOnlyString = readOnlyValue;
        }
        try
        {
            return new(new ActiveDataSource(def, create(connectionString, def.PlatformSchema, readOnlyString), null), null);
        }
        catch (ArgumentException e)
        {
            var name = readOnlyString is not null && e.ParamName == "readOnlyConnectionString" ? readOnlyVariable : variable;
            return Fail(DataSourceErrorKind.InvalidConnectionString,
                $"environment variable {name} for data source '{def.Name}' does not hold a valid connection string");
        }
    }

    private static string UnsupportedDialectMessage(string dialect) =>
        $"dialect '{dialect}' is not supported; supported dialects: {string.Join(", ", Dialects)}";

    private static DataSourceSelection Fail(DataSourceErrorKind kind, string message) => new(null, new DataSourceError(kind, message));

    private static string? Nonempty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
}
