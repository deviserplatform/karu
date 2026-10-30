using Karu.Data.Migrations;

namespace Karu.Data.PostgreSql.Tests.Migrations;

internal static class MigrationTestSupport
{
    public static ModelSnapshot ProductSnapshot() => ModelSnapshot.From([TestSupport.Product()]);

    /// <summary>
    /// A temp model folder with <c>migrations/postgresql</c> and a fresh, empty schema on the test server (design D8).
    /// Dispose drops the schema and deletes the folder. Only create it inside a <see cref="PostgresFactAttribute"/> test.
    /// </summary>
    public sealed class Workspace : IDisposable
    {
        private readonly PgSchema _schema = new();

        public string Root { get; } = Path.Combine(Path.GetTempPath(), $"karu-pgmig-{Guid.NewGuid():N}");
        public string PostgreSqlDir => Path.Combine(Root, "migrations", PostgreSqlProvider.DialectName);
        public string SnapshotPath => Path.Combine(Root, "migrations", ModelSnapshot.FileName);
        public PgSchema Schema => _schema;
        public PostgreSqlProvider Provider => _schema.Provider;

        public Workspace() => Directory.CreateDirectory(PostgreSqlDir);

        public string AddScript(string name, string sql)
        {
            var p = Path.Combine(PostgreSqlDir, name);
            File.WriteAllText(p, sql, new System.Text.UTF8Encoding(false));
            return p;
        }

        /// <summary>Writes the generated 0001_create_product.sql and the snapshot, like `karu migrations add`.</summary>
        public void AddProductMigration()
        {
            var plan = ScriptWriter.Plan(Provider, PostgreSqlDir, ModelSnapshot.Empty, ProductSnapshot());
            ScriptWriter.Write(PostgreSqlDir, plan.Script!);
            ScriptWriter.WriteSnapshot(SnapshotPath, ProductSnapshot());
        }

        public void Dispose()
        {
            _schema.Dispose();
            try { Directory.Delete(Root, true); } catch (IOException) { }
        }
    }
}
