using Karu.Data.Migrations;
using Karu.Metamodel;

namespace Karu.Data.Sqlite.Tests.Migrations;

internal static class MigrationTestSupport
{
    public static string GoldenDir => Path.Combine(TestSupport.RepoRoot(), "tests", "Karu.Data.Sqlite.Tests", "Migrations", "golden");

    public static ModelSnapshot ProductSnapshot() => ModelSnapshot.From([TestSupport.Product()]);

    /// <summary>Temp model folder with migrations/sqlite and a temp database path (file not created).</summary>
    public sealed class Workspace : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), $"karu-mig-{Guid.NewGuid():N}");
        public string SqliteDir => Path.Combine(Root, "migrations", "sqlite");
        public string SnapshotPath => Path.Combine(Root, "migrations", ModelSnapshot.FileName);
        public string DbPath => Path.Combine(Root, "app.db");
        public SqliteProvider Provider { get; }

        public Workspace()
        {
            Directory.CreateDirectory(SqliteDir);
            Provider = new SqliteProvider(DbPath);
        }

        public string AddScript(string name, string sql)
        {
            var p = Path.Combine(SqliteDir, name);
            File.WriteAllText(p, sql, new System.Text.UTF8Encoding(false));
            return p;
        }

        /// <summary>Writes the generated 0001_create_product.sql and the snapshot, like `karu migrations add`.</summary>
        public void AddProductMigration()
        {
            var plan = ScriptWriter.Plan(Provider, SqliteDir, ModelSnapshot.Empty, ProductSnapshot());
            ScriptWriter.Write(SqliteDir, plan.Script!);
            ScriptWriter.WriteSnapshot(SnapshotPath, ProductSnapshot());
        }

        public void Dispose()
        {
            try { Directory.Delete(Root, true); } catch (IOException) { }
        }
    }
}
