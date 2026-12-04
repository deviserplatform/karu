using Karu.Data.Dialect;
using Karu.Metamodel;
using static Karu.Data.Sqlite.Tests.TestSupport;

namespace Karu.Data.Sqlite.Tests;

/// <summary>Values and error mapping for mapped storage on SQLite (add-storage-mapping design D8).</summary>
public class MappedValueTests
{
    [Fact]
    public void Soft_delete_values_follow_the_strategy()
    {
        var values = new SqliteValueConverter();
        var now = new DateTime(2026, 1, 2, 3, 4, 5, 6, DateTimeKind.Utc);
        var stamp = MappedWriteGoldenSqlTests.MappedWriteEntity("T", new SoftDeleteDef(SoftDeleteKind.Timestamp, "C"));
        var flag = MappedWriteGoldenSqlTests.MappedWriteEntity("T", new SoftDeleteDef(SoftDeleteKind.Flag, "F"));
        var none = MappedWriteGoldenSqlTests.MappedWriteEntity("T", SoftDeleteDef.None);
        Assert.Equal("2026-01-02 03:04:05.006", values.ToSoftDeleteDb(stamp, now));
        Assert.Equal(1L, values.ToSoftDeleteDb(flag, now));
        Assert.Throws<InvalidOperationException>(() => values.ToSoftDeleteDb(none, now));
    }

    [Fact]
    public void Foreign_key_violation_of_a_hard_delete_is_mapped_and_a_unique_violation_is_not()
    {
        using var db = new TempDb();
        using var c = db.Open();
        Exec(c, "CREATE TABLE \"Parents\" (\"ParentID\" INTEGER PRIMARY KEY, \"Name\" TEXT)");
        Exec(c, "CREATE TABLE \"Kids\" (\"KidID\" INTEGER PRIMARY KEY, \"ParentID\" INTEGER NOT NULL REFERENCES \"Parents\"(\"ParentID\"))");
        Exec(c, "INSERT INTO \"Parents\" VALUES (1, 'a')");
        Exec(c, "INSERT INTO \"Kids\" VALUES (1, 1)");
        var parent = MappedWriteGoldenSqlTests.MappedWriteEntity("Parents", SoftDeleteDef.None, deleteMode: DeleteMode.Hard);
        var delete = db.Provider.Writes.HardDelete(parent, 1);
        using var cmd = c.CreateCommand();
        cmd.CommandText = delete.Sql.Replace("\"ThingID\"", "\"ParentID\"");
        var p = cmd.CreateParameter(); p.ParameterName = "@id"; p.Value = 1L; cmd.Parameters.Add(p);
        var ex = Assert.ThrowsAny<System.Data.Common.DbException>(() => cmd.ExecuteNonQuery());
        Assert.True(db.Provider.Errors.TryMapForeignKey(ex));
        Assert.Null(db.Provider.Errors.TryMapUnique(ex, parent));

        using var dup = c.CreateCommand();
        dup.CommandText = "INSERT INTO \"Parents\" VALUES (1, 'b')";
        var unique = Assert.ThrowsAny<System.Data.Common.DbException>(() => dup.ExecuteNonQuery());
        Assert.False(db.Provider.Errors.TryMapForeignKey(unique));
    }

    [Fact]
    public void Pilot_ux_index_is_still_mapped_to_its_field()
    {
        using var db = new TempDb();
        using var c = db.Open();
        Exec(c, "CREATE TABLE \"catalogue_product\" (\"id\" INTEGER PRIMARY KEY, \"sku\" TEXT, \"deleted_at\" TEXT)");
        Exec(c, "CREATE UNIQUE INDEX \"ux_catalogue_product_sku\" ON \"catalogue_product\" (\"sku\") WHERE \"deleted_at\" IS NULL");
        Exec(c, "INSERT INTO \"catalogue_product\" (\"sku\") VALUES ('a')");
        var ex = Assert.ThrowsAny<System.Data.Common.DbException>(() => Exec(c, "INSERT INTO \"catalogue_product\" (\"sku\") VALUES ('a')"));
        Assert.Equal("sku", db.Provider.Errors.TryMapUnique(ex, Product()));
        Assert.False(db.Provider.Errors.TryMapForeignKey(ex));
    }

    [Fact]
    public void Default_error_mapper_does_not_map_foreign_keys() =>
        Assert.False(((IDbErrorMapper)new NoForeignKeyMapper()).TryMapForeignKey(new FakeDbException()));

    private sealed class FakeDbException : System.Data.Common.DbException;

    private sealed class NoForeignKeyMapper : IDbErrorMapper
    {
        public string? TryMapUnique(System.Data.Common.DbException exception, EntityDef entity) => null;
    }
}
