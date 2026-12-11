using Karu.Data.Schema;
using static Karu.Data.Sqlite.Tests.TestSupport;

namespace Karu.Data.Sqlite.Tests;

public class SchemaIntrospectorTests
{
    private static TempDb Fixture()
    {
        var db = new TempDb();
        using var c = db.Open();
        Exec(c, File.ReadAllText(Path.Combine(RepoRoot(), "samples", "legacy-orders", "fixtures", "sqlite.sql")));
        return db;
    }

    private static DatabaseSchema Read(TempDb db, SchemaFilter? filter = null)
    {
        using var c = db.Open();
        return db.Provider.Introspector.Read(c, filter);
    }

    private static SchemaTable Table(DatabaseSchema s, string name) => s.Tables.Single(t => t.Name == name);

    [Fact]
    public void Fixture_has_the_expected_row_counts()
    {
        using var db = Fixture();
        using var c = db.Open();
        var counts = new[] { "categories", "Customers", "employees", "products", "Orders", "order_items", "order_details", "shippers", "territories" }
            .Select(t => Convert.ToInt64(Scalar(c, $"SELECT COUNT(*) FROM \"{t}\""))).ToArray();
        Assert.Equal([3L, 4L, 3L, 6L, 4L, 8L, 8L, 3L, 3L], counts);
        Assert.Equal(1L, Scalar(c, "SELECT COUNT(*) FROM products WHERE is_deleted = 1"));
        Assert.Equal(1L, Scalar(c, "SELECT COUNT(*) FROM \"Orders\" WHERE \"CancelledAt\" IS NOT NULL"));
        Assert.Equal(6L, Scalar(c, "SELECT COUNT(*) FROM product_sales"));
        Assert.Equal(0L, Scalar(c, "SELECT units_sold FROM product_sales WHERE product_id = 6"));
    }

    [Fact]
    public void Tables_and_views_of_the_fixture()
    {
        using var db = Fixture();
        var schema = Read(db);
        Assert.Equal(["Customers", "Orders", "categories", "employees", "order_details", "order_items", "product_sales", "products", "shippers", "territories"],
            schema.Tables.Select(t => t.Name).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(["product_sales"], schema.Tables.Where(t => t.IsView).Select(t => t.Name).ToArray());
        Assert.All(schema.Tables, t => Assert.Equal("main", t.Schema));
        Assert.Empty(schema.Sequences);
    }

    [Fact]
    public void Name_with_a_quote_returns_nothing_and_changes_nothing()
    {
        using var db = Fixture();
        var schema = Read(db, new SchemaFilter(Tables: ["x'); DROP TABLE products; --"]));
        Assert.Empty(schema.Tables);
        using var c = db.Open();
        Assert.Equal(6L, Scalar(c, "SELECT COUNT(*) FROM products"));
    }

    [Fact]
    public void Tables_filter_narrows_the_result()
    {
        using var db = Fixture();
        Assert.Equal(["Orders"], Read(db, new SchemaFilter(Tables: ["Orders"])).Tables.Select(t => t.Name).ToArray());
        Assert.Empty(Read(db, new SchemaFilter(Schemas: ["other"])).Tables);
    }

    [Fact]
    public void Sqlite_rowid_key()
    {
        using var db = Fixture();
        var orders = Table(Read(db), "Orders");
        var id = orders.Columns.Single(c => c.Name == "OrderID");
        Assert.Equal(TypeFamily.Integer, id.Family);
        Assert.True(id.IsIdentity);
        Assert.False(id.Nullable);
        Assert.Equal(["OrderID"], orders.PrimaryKey);
        var version = Table(Read(db), "Customers").Columns.Single(c => c.Name == "RowVersion");
        Assert.False(version.Nullable);
        Assert.Equal("1", version.Default);
        Assert.False(version.IsIdentity);
    }

    [Fact]
    public void Column_details_and_families()
    {
        using var db = Fixture();
        var schema = Read(db);
        var name = Table(schema, "products").Columns.Single(c => c.Name == "product_name");
        Assert.Equal(("VARCHAR(40)", TypeFamily.Text, 40), (name.NativeType, name.Family, name.Length));
        var families = Table(schema, "Orders").Columns.ToDictionary(c => c.Name, c => c.Family);
        Assert.Equal(TypeFamily.DateTime, families["OrderDate"]);
        Assert.Equal(TypeFamily.DateTime, families["CancelledAt"]);
        Assert.Equal(TypeFamily.Text, families["ShipCity"]);
        Assert.Equal(TypeFamily.Integer, families["CustomerID"]);
        var products = Table(schema, "products").Columns.ToDictionary(c => c.Name, c => c.Family);
        Assert.Equal(TypeFamily.Boolean, products["is_deleted"]);
        Assert.Equal(TypeFamily.Real, products["unit_price"]);
        Assert.Equal(TypeFamily.Date, Table(schema, "employees").Columns.Single(c => c.Name == "hired_on").Family);
    }

    [Theory]
    [InlineData("INT", TypeFamily.Integer)]
    [InlineData("UNSIGNED BIG INT", TypeFamily.Integer)]
    [InlineData("NVARCHAR(10)", TypeFamily.Text)]
    [InlineData("CLOB", TypeFamily.Text)]
    [InlineData("BLOB", TypeFamily.Binary)]
    [InlineData("DOUBLE PRECISION", TypeFamily.Real)]
    [InlineData("FLOAT", TypeFamily.Real)]
    [InlineData("DECIMAL(10,5)", TypeFamily.Decimal)]
    [InlineData("NUMERIC", TypeFamily.Decimal)]
    [InlineData("boolean", TypeFamily.Boolean)]
    [InlineData("DATETIME", TypeFamily.DateTime)]
    [InlineData("", TypeFamily.Other)]
    public void Declared_types_map_by_affinity(string declared, TypeFamily family) =>
        Assert.Equal(family, SqliteSchemaIntrospector.Family(declared));

    [Fact]
    public void Foreign_key_of_orders()
    {
        using var db = Fixture();
        var fks = Table(Read(db), "Orders").ForeignKeys;
        Assert.Contains(fks, f => f.Columns.SequenceEqual(["CustomerID"]) && f.TargetTable == "Customers" && f.TargetColumns.SequenceEqual(["CustomerID"]));
        Assert.Equal(2, fks.Count);
    }

    [Fact]
    public void Unique_index_on_category_names()
    {
        using var db = Fixture();
        Assert.Contains(Table(Read(db), "categories").Indexes, i => i.Unique && i.Columns.SequenceEqual(["name"]));
    }

    [Fact]
    public void Composite_key_partial_index_check_and_trigger()
    {
        using var db = Fixture();
        using (var c = db.Open())
        {
            Exec(c, "CREATE TABLE extra (a INTEGER NOT NULL, b TEXT COLLATE NOCASE, qty INTEGER CHECK (qty > (0)), "
                + "CONSTRAINT positive CHECK (a >= 0), PRIMARY KEY (b, a))");
            Exec(c, "CREATE INDEX ix_extra_a ON extra (a) WHERE qty > 5");
            Exec(c, "CREATE TRIGGER tr_extra AFTER INSERT ON extra BEGIN SELECT 1; END");
        }
        var schema = Read(db);
        var extra = Table(schema, "extra");
        Assert.Equal(["b", "a"], extra.PrimaryKey);
        Assert.Contains(extra.Indexes, i => i.Name == "ix_extra_a" && i.Predicate == "qty > 5" && !i.Unique);
        Assert.Contains(extra.Checks, k => k.Name is null && k.Expression == "qty > (0)");
        Assert.Contains(extra.Checks, k => k.Name == "positive" && k.Expression == "a >= 0");
        Assert.Equal("NOCASE", extra.Columns.Single(c => c.Name == "b").Collation);
        Assert.True(extra.HasTriggers);
        Assert.False(Table(schema, "products").HasTriggers);
        Assert.False(extra.Columns.Single(c => c.Name == "a").IsIdentity);
    }

    [Fact]
    public void Read_only_session_returns_the_schema_and_leaves_the_file_unchanged()
    {
        using var db = Fixture();
        var before = File.ReadAllBytes(db.Path);
        DatabaseSchema schema;
        using (var session = db.Provider.OpenReadOnlySession())
            schema = db.Provider.Introspector.Read(session.Connection, null, session.Transaction);
        Assert.Equal(10, schema.Tables.Count);
        Assert.Equal(before, File.ReadAllBytes(db.Path));
    }
}
