using System.Data.Common;
using Karu.Data.Sqlite;
using Karu.Metamodel;

namespace Karu.Data.Sqlite.Tests;

internal static class TestSupport
{
    public static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Karu.slnx not found above " + AppContext.BaseDirectory);
    }

    public static string GoldenDir => Path.Combine(RepoRoot(), "tests", "Karu.Data.Sqlite.Tests", "golden");

    public static FieldDef Field(string name, FieldType type, bool required = true, bool unique = false,
        int precision = 12, int scale = 2, IReadOnlyList<string>? values = null) =>
        new(name, type, Naming.Column(name), Label.ForField("catalogue", "Product", name),
            required: required, unique: unique, enumValues: values, precision: precision, scale: scale);

    public static EntityDef Product() => new("catalogue", "Product",
    [
        Field("sku", FieldType.String, unique: true),
        Field("name", FieldType.String),
        Field("brand", FieldType.String),
        Field("category", FieldType.Enum, values: ["Phones", "Laptops", "Tablets", "Televisions", "Audio", "Accessories"]),
        Field("price", FieldType.Decimal, precision: 12, scale: 2),
        Field("warrantyMonths", FieldType.Int),
    ]);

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

    public static void Exec(DbConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    public static object? Scalar(DbConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }
}
