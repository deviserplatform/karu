using System.Data.Common;
using Karu.Data.Sqlite;
using Karu.Metamodel;

namespace Karu.Data.Sqlite.Tests;

internal static class TestSupport
{
    public static string RepoRoot() => Karu.Tests.TestSupport.RepoRoot();

    public static string GoldenDir => Path.Combine(RepoRoot(), "tests", "Karu.Data.Sqlite.Tests", "golden");

    public static FieldDef Field(string name, FieldType type, bool required = true, bool unique = false,
        int precision = 12, int scale = 2, IReadOnlyList<string>? values = null) =>
        Karu.Tests.TestSupport.Field(name, type, required, unique, precision, scale, values);

    public static EntityDef Product() => Karu.Tests.TestSupport.Product();

    public static AppModel Catalogue() => Karu.Tests.TestSupport.Catalogue();

    public sealed class TempDb : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"karu-{Guid.NewGuid():N}.db");
        public SqliteProvider Provider { get; }
        public TempDb() => Provider = new SqliteProvider(Path);
        public DbConnection Open() => Provider.Connections.Open();
        public void Dispose()
        {
            foreach (var f in new[] { Path, Path + "-wal", Path + "-shm", Path + "-journal" })
                if (File.Exists(f)) File.Delete(f);
        }
    }

    public static void Exec(DbConnection c, string sql) => Karu.Tests.TestSupport.Exec(c, sql);

    public static object? Scalar(DbConnection c, string sql) => Karu.Tests.TestSupport.Scalar(c, sql);
}
