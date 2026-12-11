using Karu.Data.Schema;
using static Karu.Data.PostgreSql.Tests.TestSupport;

namespace Karu.Data.PostgreSql.Tests;

public class SchemaIntrospectorTests
{
    private static PgSchema Fixture()
    {
        var schema = new PgSchema();
        using var c = schema.Open();
        Exec(c, File.ReadAllText(Path.Combine(RepoRoot(), "samples", "legacy-orders", "fixtures", "postgresql.sql")));
        return schema;
    }

    private static DatabaseSchema Read(PgSchema pg, SchemaFilter? filter = null)
    {
        using var c = pg.Open();
        return pg.Provider.Introspector.Read(c, filter);
    }

    private static SchemaTable Table(DatabaseSchema s, string name) => s.Tables.Single(t => t.Name == name);

    [PostgresFact]
    public void Fixture_has_the_expected_row_counts()
    {
        using var pg = Fixture();
        using var c = pg.Open();
        var counts = new[] { "categories", "Customers", "employees", "products", "Orders", "order_items", "order_details", "shippers", "territories" }
            .Select(t => Convert.ToInt64(Scalar(c, $"SELECT COUNT(*) FROM \"{t}\""))).ToArray();
        Assert.Equal([3L, 4L, 3L, 6L, 4L, 8L, 8L, 3L, 3L], counts);
        Assert.Equal(1L, Scalar(c, "SELECT COUNT(*) FROM products WHERE is_deleted"));
        Assert.Equal(1L, Scalar(c, "SELECT COUNT(*) FROM \"Orders\" WHERE \"CancelledAt\" IS NOT NULL"));
        Assert.Equal(6L, Scalar(c, "SELECT COUNT(*) FROM product_sales"));
        Assert.Equal(0L, Scalar(c, "SELECT units_sold FROM product_sales WHERE product_id = 6"));
    }

    [PostgresFact]
    public void Tables_and_views_of_the_fixture()
    {
        using var pg = Fixture();
        var schema = Read(pg);
        Assert.Equal(["Customers", "Orders", "categories", "employees", "order_details", "order_items", "product_sales", "products", "shippers", "territories"],
            schema.Tables.Select(t => t.Name).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(["product_sales"], schema.Tables.Where(t => t.IsView).Select(t => t.Name).ToArray());
        Assert.All(schema.Tables, t => Assert.Equal(pg.Name, t.Schema));
    }

    [PostgresFact]
    public void Name_with_a_quote_returns_nothing_and_changes_nothing()
    {
        using var pg = Fixture();
        var schema = Read(pg, new SchemaFilter(Tables: ["x'); DROP TABLE products; --"]));
        Assert.Empty(schema.Tables);
        using var c = pg.Open();
        Assert.Equal(6L, Scalar(c, "SELECT COUNT(*) FROM products"));
    }

    [PostgresFact]
    public void Postgresql_identity_and_numeric()
    {
        using var pg = Fixture();
        var schema = Read(pg);
        var id = Table(schema, "Orders").Columns.Single(c => c.Name == "OrderID");
        Assert.Equal((TypeFamily.Integer, "integer", true, false), (id.Family, id.NativeType, id.IsIdentity, id.Nullable));
        var price = Table(schema, "products").Columns.Single(c => c.Name == "unit_price");
        Assert.Equal((TypeFamily.Decimal, 10, 2), (price.Family, price.Precision, price.Scale));
        Assert.Equal("numeric(10,2)", price.NativeType);
        Assert.Equal("0", price.Default);
        var name = Table(schema, "products").Columns.Single(c => c.Name == "product_name");
        Assert.Equal((40, "C", "character varying(40)"), (name.Length, name.Collation, name.NativeType));
        Assert.True(Table(schema, "employees").Columns.Single(c => c.Name == "employee_id").IsIdentity); // serial
        Assert.True(Table(schema, "categories").Columns.Single(c => c.Name == "category_id").IsIdentity);
        Assert.False(Table(schema, "products").Columns.Single(c => c.Name == "discontinued").IsIdentity);
        Assert.Equal(["OrderID"], Table(schema, "Orders").PrimaryKey);
    }

    [PostgresFact]
    public void Foreign_key_of_orders()
    {
        using var pg = Fixture();
        var fks = Table(Read(pg), "Orders").ForeignKeys;
        Assert.Contains(fks, f => f.Columns.SequenceEqual(["CustomerID"]) && f.TargetSchema == pg.Name
            && f.TargetTable == "Customers" && f.TargetColumns.SequenceEqual(["CustomerID"]) && f.Name is not null);
        Assert.Equal(2, fks.Count);
    }

    [PostgresFact]
    public void Unique_index_on_category_names()
    {
        using var pg = Fixture();
        Assert.Contains(Table(Read(pg), "categories").Indexes, i => i.Unique && i.Columns.SequenceEqual(["name"]));
    }

    [PostgresFact]
    public void Same_families_as_the_sqlite_fixture()
    {
        using var pg = Fixture();
        var families = Table(Read(pg), "Orders").Columns.ToDictionary(c => c.Name, c => c.Family);
        Assert.Equal(new Dictionary<string, TypeFamily>
        {
            ["OrderID"] = TypeFamily.Integer, ["CustomerID"] = TypeFamily.Integer, ["EmployeeID"] = TypeFamily.Integer,
            ["OrderDate"] = TypeFamily.DateTime, ["ShipCity"] = TypeFamily.Text, ["CancelledAt"] = TypeFamily.DateTime,
        }, families);
        Assert.Equal(TypeFamily.Boolean, Table(Read(pg), "products").Columns.Single(c => c.Name == "is_deleted").Family);
        Assert.Equal(TypeFamily.Date, Table(Read(pg), "employees").Columns.Single(c => c.Name == "hired_on").Family);
    }

    [PostgresFact]
    public void Partial_index_check_trigger_and_sequence()
    {
        using var pg = Fixture();
        using (var c = pg.Open())
        {
            Exec(c, "CREATE TABLE extra (a integer NOT NULL, b text, qty integer CONSTRAINT qty_positive CHECK (qty > 0), id bigserial, PRIMARY KEY (b, a))");
            Exec(c, "CREATE UNIQUE INDEX ix_extra_a ON extra (a, b) WHERE qty > 5");
            Exec(c, "CREATE FUNCTION extra_fn() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RETURN NEW; END $$");
            Exec(c, "CREATE TRIGGER tr_extra BEFORE INSERT ON extra FOR EACH ROW EXECUTE FUNCTION extra_fn()");
        }
        var schema = Read(pg);
        var extra = Table(schema, "extra");
        Assert.Equal(["b", "a"], extra.PrimaryKey);
        Assert.Contains(extra.Indexes, i => i.Name == "ix_extra_a" && i.Unique && i.Columns.SequenceEqual(["a", "b"]) && i.Predicate == "(qty > 5)");
        Assert.Contains(extra.Checks, k => k.Name == "qty_positive" && k.Expression == "(qty > 0)");
        Assert.True(extra.HasTriggers);
        Assert.False(Table(schema, "products").HasTriggers); // foreign-key constraint triggers are internal
        Assert.Contains(schema.Sequences, s => s.Name == "extra_id_seq" && s.NativeType == "bigint" && s.OwnerTable == "extra" && s.OwnerColumn == "id");
        Assert.Contains(schema.Sequences, s => s.Name == "employees_employee_id_seq" && s.OwnerTable == "employees");
    }

    [PostgresFact]
    public void A_named_second_schema_is_read_on_request_only()
    {
        using var pg = Fixture();
        var other = "o_" + Guid.NewGuid().ToString("N");
        using var c = pg.Open();
        try
        {
            Exec(c, $"CREATE SCHEMA \"{other}\"");
            Exec(c, $"CREATE TABLE \"{other}\".remote (id integer PRIMARY KEY, order_id integer REFERENCES \"{pg.Name}\".\"Orders\" (\"OrderID\"))");

            Assert.DoesNotContain(pg.Provider.Introspector.Read(c).Tables, t => t.Name == "remote");

            var both = pg.Provider.Introspector.Read(c, new SchemaFilter([other, pg.Name], ["remote", "Orders"]));
            Assert.Equal([(other, "remote"), (pg.Name, "Orders")], both.Tables.Select(t => (t.Schema, t.Name)).OrderBy(t => t.Item1 == other ? 0 : 1).ToArray());
            var fk = Assert.Single(both.Tables.Single(t => t.Name == "remote").ForeignKeys);
            Assert.Equal((pg.Name, "Orders", "OrderID"), (fk.TargetSchema, fk.TargetTable, fk.TargetColumns.Single()));

            var only = pg.Provider.Introspector.Read(c, new SchemaFilter([other]));
            Assert.Equal(["remote"], only.Tables.Select(t => t.Name).ToArray());
        }
        finally { Exec(c, $"DROP SCHEMA IF EXISTS \"{other}\" CASCADE"); }
    }

    [PostgresFact]
    public void Read_only_session_returns_the_schema()
    {
        using var pg = Fixture();
        DatabaseSchema schema;
        using (var session = pg.Provider.OpenReadOnlySession())
            schema = pg.Provider.Introspector.Read(session.Connection, null, session.Transaction);
        Assert.Equal(10, schema.Tables.Count);
        using var c = pg.Open();
        Assert.Equal(6L, Scalar(c, "SELECT COUNT(*) FROM products"));
    }
}
