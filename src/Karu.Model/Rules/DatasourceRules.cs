using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

/// <summary>Data source checks the schema leaves open: the dialect, the keys each dialect takes, and the required
/// default entry. The schema keeps a plain dialect string because oneOf branch scoring cannot tell
/// "wrong dialect" from "keys of the other dialect" in a readable way.</summary>
static class DatasourceRules
{
    /// <summary>The supported dialects with the one key each takes and an example of it.</summary>
    static readonly (string Dialect, string Key, string Example)[] Shapes =
    [
        ("sqlite", "file", "file: data/app.db"),
        ("postgresql", "connectionEnv", "connectionEnv: KARU_POSTGRES_CONNECTION"),
        ("sqlserver", "connectionEnv", "connectionEnv: KARU_SQLSERVER_CONNECTION"),
    ];

    /// <summary>The platformSchema names SQL Server reserves, besides every name starting with <c>db_</c>.</summary>
    static readonly string[] SqlServerReserved = ["sys", "guest", "information_schema"];

    static readonly string[] AllowedKeys = ["dialect", "file", "connectionEnv", "platformSchema", "readOnlyConnectionEnv"];

    public static string SupportedList => string.Join(", ", Shapes.Select(s => s.Dialect));

    /// <summary>The dialect names declared by well-formed entries, in declaration order (unknown names included).</summary>
    public static IReadOnlyList<string> DeclaredDialects(YamlFile? datasources) =>
        datasources?.Root is YMap root
            ? root.Entries.Select(e => (e.Value as YMap)?["dialect"] as YScalar).OfType<YScalar>().Select(s => s.Value).Distinct().ToList()
            : [];

    /// <summary>The names of the data sources declared with <paramref name="dialect"/>, in declaration order.</summary>
    public static IReadOnlyList<string> NamesOf(YamlFile? datasources, string dialect) =>
        datasources?.Root is YMap root
            ? root.Entries.Where(e => (e.Value as YMap)?["dialect"] is YScalar d && d.Value == dialect).Select(e => e.Key.Value).ToList()
            : [];

    public static void Check(YamlFile? datasources, bool hasMappedEntity, bool hasSqlQuery, List<Diagnostic> diags)
    {
        if (datasources == null) return;   // missing file: KARU701 already reported
        if (datasources.Root is not YMap root)
        {
            if (datasources.Root == null && !diags.Any(d => d.File == datasources.Path && d.Severity == Severity.Error))
                diags.Add(Diagnostic.FileError(datasources.Path, Codes.DefaultDatasourceMissing, DefaultMissing));
            return;   // a non-mapping root has been reported by the schema check
        }
        if (root.KeyOf("default") == null)
            diags.Add(Diagnostic.FileError(datasources.Path, Codes.DefaultDatasourceMissing, DefaultMissing));

        foreach (var (key, node) in root.Entries)
        {
            if (node is not YMap entry || entry["dialect"] is not YScalar dialect) continue;
            var shape = Shapes.FirstOrDefault(s => s.Dialect == dialect.Value);
            if (shape.Dialect == null)
            {
                diags.Add(Diagnostic.Error(dialect, Codes.UnsupportedDialect,
                    $"dialect '{dialect.Value}' is not supported; the supported dialects are {SupportedList}"));
                continue;
            }
            var foreign = false;
            // postgresql and sqlserver share connectionEnv: the first shape of a key names it, so one key gives one diagnostic.
            foreach (var other in Shapes.Where(s => s.Key != shape.Key).GroupBy(s => s.Key).Select(g => g.First()))
                if (entry.KeyOf(other.Key) is { } otherKey)
                {
                    foreign = true;
                    diags.Add(Diagnostic.Error(otherKey, Codes.KeyOfOtherDialect,
                        $"'{other.Key}' belongs to a {other.Dialect} data source; a {shape.Dialect} data source takes '{shape.Key}', " +
                        $"so replace it in '{key.Value}', e.g. {shape.Example}"));
                }
            // A missing key is not reported twice: the foreign key or an unknown key (schema error) already says what to fix.
            var unknown = entry.Entries.Any(e => !AllowedKeys.Contains(e.Key.Value));
            if (!foreign && !unknown && entry.KeyOf(shape.Key) == null)
                diags.Add(Diagnostic.Error(key, Codes.MissingRequired,
                    $"a {shape.Dialect} data source needs '{shape.Key}'; add it to '{key.Value}', e.g. {shape.Example}"));
            CheckPlatformSchema(key, entry, shape.Dialect, hasMappedEntity, diags);
            CheckReadOnlyLogin(key, entry, shape.Dialect, hasSqlQuery, diags);
        }
    }

    /// <summary>KARU704 for readOnlyConnectionEnv on sqlite or postgresql; KARU202 for a sqlserver data source without it when
    /// the model has sql queries. Without sql queries the key is allowed and not needed.</summary>
    static void CheckReadOnlyLogin(YScalar key, YMap entry, string dialect, bool hasSqlQuery, List<Diagnostic> diags)
    {
        var setting = entry.KeyOf("readOnlyConnectionEnv");
        if (dialect != "sqlserver")
        {
            if (setting != null)
                diags.Add(Diagnostic.Error(setting, Codes.KeyOfOtherDialect,
                    $"'readOnlyConnectionEnv' belongs to a sqlserver data source; remove it from '{key.Value}'"));
            return;
        }
        if (setting == null && hasSqlQuery)
            diags.Add(Diagnostic.Error(key, Codes.MissingRequired,
                $"a sqlserver data source needs 'readOnlyConnectionEnv' when the model has sql queries; add it to '{key.Value}', e.g. readOnlyConnectionEnv: KARU_SQLSERVER_READONLY"));
    }

    /// <summary>KARU725 (platformSchema on sqlite, a name the dialect reserves) and KARU726 (a postgresql data source without
    /// platformSchema in a mapped model).</summary>
    static void CheckPlatformSchema(YScalar key, YMap entry, string dialect, bool hasMappedEntity, List<Diagnostic> diags)
    {
        var setting = entry.KeyOf("platformSchema");
        if (dialect == "sqlite")
        {
            if (setting != null)
                diags.Add(Diagnostic.Error(setting, Codes.PlatformSchema,
                    "platformSchema is for postgresql data sources; a sqlite data source keeps the platform tables in the database file, so remove it"));
            return;
        }
        if (setting == null)
        {
            // Mapped entities are refused on sqlserver (KARU727), so the warning is PostgreSQL's alone.
            if (hasMappedEntity && dialect == "postgresql")
                diags.Add(Diagnostic.Warning(key, Codes.PlatformSchemaMissing,
                    "platform tables will be created in the connection's current schema, next to the mapped tables; set platformSchema, e.g. platformSchema: karu"));
            return;
        }
        if (entry["platformSchema"] is not YScalar { Value: { } name } value) return;
        switch (dialect)
        {
            case "postgresql" when name.StartsWith("pg_", StringComparison.Ordinal):
                diags.Add(Diagnostic.Error(value, Codes.PlatformSchema,
                    $"platformSchema '{name}' starts with 'pg_', which PostgreSQL reserves for its own schemas; choose another name, e.g. karu"));
                break;
            case "sqlserver" when SqlServerReserved.Contains(name, StringComparer.Ordinal) || name.StartsWith("db_", StringComparison.Ordinal):
                diags.Add(Diagnostic.Error(value, Codes.PlatformSchema,
                    $"platformSchema '{name}' is reserved by SQL Server (sys, guest, information_schema and names starting with 'db_'); choose another name, e.g. karu"));
                break;
        }
    }

    const string DefaultMissing =
        "the data source 'default' is required; declare it in infra/datasources.yaml, e.g. default: { dialect: sqlite, file: data/app.db }";
}
