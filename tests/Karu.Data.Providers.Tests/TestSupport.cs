using Karu.Data.Migrations;
using Karu.Metamodel;

namespace Karu.Data.Providers.Tests;

internal static class TestSupport
{
    public static DataSourceDef SqliteDef(string name = "default", string? file = "data/backoffice.db") => new(name, "sqlite", file);

    public static DataSourceDef PostgresDef(string name = "postgres", string env = "KARU_POSTGRES_CONNECTION") => new(name, "postgresql", null, env);

    public static DataSourceDef SqlServerDef(string name = "sqlserver", string env = "KARU_SQLSERVER_CONNECTION") => new(name, "sqlserver", null, env);

    public static AppModel AppWith(params DataSourceDef[] dataSources) => new("backoffice", "Backoffice", [], dataSources);

    /// <summary>Environment lookup over a fixed map; nothing else is set.</summary>
    public static Func<string, string?> Env(params (string Name, string Value)[] vars) =>
        n => vars.FirstOrDefault(v => v.Name == n).Value;

    private static FieldDef Field(string entity, string name, FieldType type, bool unique = false) =>
        new(name, type, Naming.Column(name), Label.ForField("catalogue", entity, name), required: true, unique: unique, precision: 12, scale: 2);

    public static ModelSnapshot Brand() => ModelSnapshot.From([new EntityDef("catalogue", "Brand", [Field("Brand", "name", FieldType.String, unique: true)])]);

    /// <summary>Temp model root; deleted on dispose.</summary>
    public sealed class Workspace : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), $"karu-providers-{Guid.NewGuid():N}");
        public string MigrationsDir => Path.Combine(Root, "migrations");
        public string DialectDir(string dialect) => Path.Combine(MigrationsDir, dialect);
        public string SnapshotPath => Path.Combine(MigrationsDir, ModelSnapshot.FileName);

        public Workspace() => Directory.CreateDirectory(Root);

        public void AddScript(string dialect, string name, string sql = "SELECT 1;")
        {
            Directory.CreateDirectory(DialectDir(dialect));
            File.WriteAllText(Path.Combine(DialectDir(dialect), name), sql);
        }

        public void Dispose()
        {
            try { Directory.Delete(Root, true); } catch (IOException) { }
        }
    }
}
