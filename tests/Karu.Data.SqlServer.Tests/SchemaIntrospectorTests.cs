using System.Data.Common;
using Karu.Data.Schema;
using static Karu.Data.SqlServer.Tests.TestSupport;

namespace Karu.Data.SqlServer.Tests;

/// <summary>Loads the legacy fixtures into the default schema of the connection's login, one <c>GO</c> batch at a time.</summary>
public static class SqlServerLegacyFixtures
{
    public static string OrdersPath => Path.Combine(RepoRoot(), "samples", "legacy-orders", "fixtures", "sqlserver.sql");

    public static string ExtrasPath => Path.Combine(RepoRoot(), "tests", "Karu.Data.SqlServer.Tests", "fixtures", "sqlserver-legacy-extras.sql");

    /// <summary>Runs <c>samples/legacy-orders/fixtures/sqlserver.sql</c> on <paramref name="connection"/>.</summary>
    public static void LoadOrders(DbConnection connection) => Run(connection, OrdersPath);

    /// <summary>Runs <c>tests/Karu.Data.SqlServer.Tests/fixtures/sqlserver-legacy-extras.sql</c> on <paramref name="connection"/>.</summary>
    public static void LoadExtras(DbConnection connection) => Run(connection, ExtrasPath);

    private static void Run(DbConnection connection, string path)
    {
        foreach (var batch in new SqlServerMigrationSessionSql().Batches(File.ReadAllText(path)))
        {
            using var command = connection.CreateCommand();
            command.CommandText = batch;
            command.ExecuteNonQuery();
        }
    }
}

public class SchemaIntrospectorTests
{
    private static TestDb Fixture(bool extras = false)
    {
        var db = new TestDb();
        try
        {
            using var c = db.Open();
            SqlServerLegacyFixtures.LoadOrders(c);
            if (extras) SqlServerLegacyFixtures.LoadExtras(c);
            return db;
        }
        catch { db.Dispose(); throw; }
    }

    private static DatabaseSchema Read(TestDb db, SchemaFilter? filter = null)
    {
        using var c = db.Open();
        return db.Provider.Introspector.Read(c, filter);
    }

    private static SchemaTable Table(DatabaseSchema s, string name) => s.Tables.Single(t => t.Name == name);

    private static SchemaColumn Column(DatabaseSchema s, string table, string column) => Table(s, table).Columns.Single(c => c.Name == column);

    private static object? Scalar(DbConnection c, string sql)
    {
        using var command = c.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    private static void Run(DbConnection c, string sql)
    {
        using var command = c.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    [SqlServerFact]
    public void Fixture_has_the_expected_row_counts()
    {
        using var db = Fixture();
        using var c = db.Open();
        var counts = new[] { "categories", "Customers", "employees", "products", "Orders", "order_items", "order_details", "shippers", "territories" }
            .Select(t => Convert.ToInt64(Scalar(c, $"SELECT COUNT(*) FROM [{t}]"))).ToArray();
        Assert.Equal([3L, 4L, 3L, 6L, 4L, 8L, 8L, 3L, 3L], counts);
        Assert.Equal(1L, Convert.ToInt64(Scalar(c, "SELECT COUNT(*) FROM products WHERE is_deleted = 1")));
        Assert.Equal(1L, Convert.ToInt64(Scalar(c, "SELECT COUNT(*) FROM [Orders] WHERE [CancelledAt] IS NOT NULL")));
        Assert.Equal(6L, Convert.ToInt64(Scalar(c, "SELECT COUNT(*) FROM product_sales")));
        Assert.Equal(0L, Convert.ToInt64(Scalar(c, "SELECT units_sold FROM product_sales WHERE product_id = 6") ?? -1));
    }

    [SqlServerFact]
    public void Tables_and_views_on_sql_server()
    {
        using var db = Fixture();
        var schema = Read(db);
        Assert.Equal(["Customers", "Orders", "categories", "employees", "order_details", "order_items", "product_sales", "products", "shippers", "territories"],
            schema.Tables.Select(t => t.Name).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(["product_sales"], schema.Tables.Where(t => t.IsView).Select(t => t.Name).ToArray());
        Assert.All(schema.Tables, t => Assert.Equal(db.Name, t.Schema));
        Assert.Equal(["Customers", "Orders"], Read(db, new SchemaFilter(Tables: ["Orders", "Customers"])).Tables.Select(t => t.Name).ToArray());
    }

    [SqlServerFact]
    public void Name_with_a_quote_returns_nothing_and_changes_nothing()
    {
        using var db = Fixture();
        Assert.Empty(Read(db, new SchemaFilter(Tables: ["x'); DROP TABLE products; --"])).Tables);
        Assert.Empty(Read(db, new SchemaFilter(["x'); DROP TABLE products; --"])).Tables);
        using (var c = db.Open())
        {
            Run(c, "CREATE TABLE [it's]]ok] (a int NOT NULL PRIMARY KEY)");
            Assert.Equal(6L, Convert.ToInt64(Scalar(c, "SELECT COUNT(*) FROM products")));
        }
        var found = Read(db, new SchemaFilter(Tables: ["it's]ok"]));
        Assert.Equal(["it's]ok"], found.Tables.Select(t => t.Name).ToArray());
        Assert.Equal(["a"], found.Tables.Single().PrimaryKey);
    }

    [SqlServerFact]
    public void Identity_rowversion_and_computed_columns()
    {
        using var db = Fixture(extras: true);
        var schema = Read(db);
        var stock = Table(schema, "stock");
        var id = stock.Columns.Single(c => c.Name == "stock_id");
        Assert.Equal((TypeFamily.Integer, "int", true, false, false), (id.Family, id.NativeType, id.IsIdentity, id.Nullable, id.IsGenerated));
        Assert.Equal(["stock_id"], stock.PrimaryKey);

        var version = stock.Columns.Single(c => c.Name == "Version");
        Assert.Equal((TypeFamily.Binary, "rowversion", true, false), (version.Family, version.NativeType, version.IsGenerated, version.IsIdentity));
        var total = stock.Columns.Single(c => c.Name == "Total");
        Assert.Equal((TypeFamily.Decimal, "money", true, false), (total.Family, total.NativeType, total.IsGenerated, total.IsIdentity));
        Assert.Equal(["Version", "Total"], stock.Columns.Where(c => c.IsGenerated).Select(c => c.Name).ToArray());
        Assert.All(Table(schema, "Orders").Columns, c => Assert.False(c.IsGenerated));
    }

    [SqlServerFact]
    public void Same_families_as_the_other_providers()
    {
        using var db = Fixture();
        var schema = Read(db);
        Assert.Equal(new Dictionary<string, TypeFamily>
        {
            ["OrderID"] = TypeFamily.Integer, ["CustomerID"] = TypeFamily.Integer, ["EmployeeID"] = TypeFamily.Integer,
            ["OrderDate"] = TypeFamily.DateTime, ["ShipCity"] = TypeFamily.Text, ["CancelledAt"] = TypeFamily.DateTime,
        }, Table(schema, "Orders").Columns.ToDictionary(c => c.Name, c => c.Family));
        Assert.Equal(TypeFamily.Boolean, Column(schema, "products", "is_deleted").Family);
        Assert.Equal(TypeFamily.Date, Column(schema, "employees", "hired_on").Family);
        Assert.Equal(TypeFamily.Uuid, Column(schema, "shippers", "shipper_id").Family);
        Assert.Equal(TypeFamily.Decimal, Column(schema, "products", "unit_price").Family);
    }

    [SqlServerFact]
    public void Native_type_text_and_lengths_of_the_legacy_orders_fixture()
    {
        using var db = Fixture();
        var schema = Read(db);
        var name = Column(schema, "products", "product_name");
        Assert.Equal(("varchar(40)", 40, "Latin1_General_100_BIN2", TypeFamily.Text), (name.NativeType, name.Length, name.Collation, name.Family));
        var description = Column(schema, "categories", "description");
        Assert.Equal(("varchar(max)", (int?)null, "Latin1_General_100_BIN2"), (description.NativeType, description.Length, description.Collation));
        var code = Column(schema, "Customers", "CustomerCode");
        Assert.Equal(("char(8)", 8), (code.NativeType, code.Length));
        var price = Column(schema, "products", "unit_price");
        Assert.Equal(("decimal(10,2)", 10, 2), (price.NativeType, price.Precision, price.Scale));
        Assert.Equal("datetime2(3)", Column(schema, "Orders", "OrderDate").NativeType);
        Assert.Equal("date", Column(schema, "employees", "hired_on").NativeType);
        Assert.Equal("bit", Column(schema, "products", "discontinued").NativeType);
        Assert.Equal("uniqueidentifier", Column(schema, "shippers", "shipper_id").NativeType);
        Assert.Equal("smallint", Column(schema, "categories", "category_id").NativeType);
        Assert.Equal("bigint", Column(schema, "products", "product_id").NativeType);
        Assert.Equal("int", Column(schema, "Orders", "OrderID").NativeType);
        Assert.True(Column(schema, "employees", "employee_id").IsIdentity);
        Assert.True(Column(schema, "products", "product_id").IsIdentity);
        Assert.False(Column(schema, "products", "discontinued").IsIdentity);
        Assert.False(Column(schema, "shippers", "shipper_id").IsIdentity);
        Assert.False(Column(schema, "Orders", "CustomerID").Nullable);
        Assert.True(Column(schema, "Orders", "CancelledAt").Nullable);
    }

    [SqlServerFact]
    public void Native_type_text_of_the_extras_stock_table()
    {
        using var db = Fixture(extras: true);
        var stock = Table(Read(db), "stock");
        var actual = stock.Columns.ToDictionary(c => c.Name, c => (c.NativeType, c.Family, c.Length, c.Precision, c.Scale));
        Assert.Equal(new Dictionary<string, (string, TypeFamily, int?, int?, int?)>
        {
            ["stock_id"] = ("int", TypeFamily.Integer, null, null, null),
            ["code"] = ("nchar(4)", TypeFamily.Text, 4, null, null),
            ["qty"] = ("tinyint", TypeFamily.Integer, null, null, null),
            ["price"] = ("money", TypeFamily.Decimal, null, 19, 4),
            ["small_price"] = ("smallmoney", TypeFamily.Decimal, null, 10, 4),
            ["note"] = ("nvarchar(max)", TypeFamily.Text, null, null, null),
            ["ratio"] = ("float", TypeFamily.Real, null, null, null),
            ["stamp"] = ("datetime", TypeFamily.DateTime, null, null, null),
            ["minute"] = ("smalldatetime", TypeFamily.DateTime, null, null, null),
            ["at"] = ("datetimeoffset(3)", TypeFamily.DateTime, null, null, null),
            ["Version"] = ("rowversion", TypeFamily.Binary, null, null, null),
            ["Total"] = ("money", TypeFamily.Decimal, null, 19, 4),
        }, actual);
        Assert.Equal(["stock_id", "code", "qty", "price", "small_price", "note", "ratio", "stamp", "minute", "at", "Version", "Total"],
            stock.Columns.Select(c => c.Name).ToArray());
        Assert.False(stock.Columns.Single(c => c.Name == "qty").Nullable);
    }

    [SqlServerFact]
    public void Defaults_without_their_wrapping_parentheses()
    {
        using var db = Fixture();
        var schema = Read(db);
        Assert.Equal("0", Column(schema, "products", "unit_price").Default);
        Assert.Equal("0", Column(schema, "products", "discontinued").Default);
        Assert.Equal("1", Column(schema, "Customers", "RowVersion").Default);
        Assert.Equal("newid()", Column(schema, "shippers", "shipper_id").Default);
        Assert.Null(Column(schema, "products", "product_name").Default);
        Assert.Null(Column(schema, "Orders", "OrderID").Default);

        using (var c = db.Open())
            Run(c, "CREATE TABLE defaults_probe (id int NOT NULL, a nvarchar(20) DEFAULT N'(x)(y)', b int DEFAULT (1 + (2)), c datetime2 DEFAULT (getdate()), d varchar(5) DEFAULT 'it''s)')");
        var probe = Table(Read(db), "defaults_probe");
        Assert.Equal("N'(x)(y)'", probe.Columns.Single(c => c.Name == "a").Default);
        Assert.Equal("(1)+(2)", probe.Columns.Single(c => c.Name == "b").Default);
        Assert.Equal("getdate()", probe.Columns.Single(c => c.Name == "c").Default);
        Assert.Equal("'it''s)'", probe.Columns.Single(c => c.Name == "d").Default);
    }

    [SqlServerFact]
    public void Keys_indexes_foreign_keys_and_checks()
    {
        using var db = Fixture();
        using (var c = db.Open())
        {
            Run(c, "CREATE TABLE extra (a int NOT NULL, b varchar(10) NOT NULL, qty int CONSTRAINT qty_positive CHECK (qty > 0), order_id int, PRIMARY KEY (b, a), " +
                   "CONSTRAINT fk_extra_order FOREIGN KEY (order_id) REFERENCES [Orders] ([OrderID]))");
            Run(c, "CREATE UNIQUE INDEX ix_extra_a ON extra (a, b) WHERE qty > 5");
        }
        var schema = Read(db);
        var extra = Table(schema, "extra");
        Assert.Equal(["b", "a"], extra.PrimaryKey);
        Assert.Contains(extra.Indexes, i => i.Name == "ix_extra_a" && i.Unique && i.Columns.SequenceEqual(["a", "b"]) && i.Predicate == "([qty]>(5))");
        Assert.Contains(extra.Checks, k => k.Name == "qty_positive" && k.Expression == "([qty]>(0))");
        var fk = Assert.Single(extra.ForeignKeys);
        Assert.Equal(("fk_extra_order", db.Name, "Orders", "OrderID"), (fk.Name, fk.TargetSchema, fk.TargetTable, fk.TargetColumns.Single()));
        Assert.Equal(["order_id"], fk.Columns);
        Assert.Contains(Table(schema, "categories").Indexes, i => i.Unique && i.Columns.SequenceEqual(["name"]));
        Assert.Equal(2, Table(schema, "Orders").ForeignKeys.Count);
        Assert.Equal(["order_id", "product_id"], Table(schema, "order_details").PrimaryKey);
        Assert.Contains(Table(schema, "Orders").ForeignKeys, f => f.Columns.SequenceEqual(["CustomerID"]) && f.TargetTable == "Customers" && f.Name is not null);
    }

    [SqlServerFact]
    public void Trigger_flag_on_stock_only()
    {
        using var db = Fixture(extras: true);
        var schema = Read(db);
        Assert.True(Table(schema, "stock").HasTriggers);
        Assert.False(Table(schema, "stock_audit").HasTriggers);
        Assert.False(Table(schema, "Orders").HasTriggers);
        Assert.False(Table(schema, "product_sales").HasTriggers);

        using (var c = db.Open()) Run(c, "DISABLE TRIGGER stock_touch ON stock");
        Assert.False(Table(Read(db), "stock").HasTriggers);
    }

    [SqlServerFact]
    public void Sequence_and_collations_of_the_extras_fixture()
    {
        using var db = Fixture(extras: true);
        var schema = Read(db);
        var seq = Assert.Single(schema.Sequences);
        Assert.Equal((db.Name, "stock_seq", "bigint", (string?)null, (string?)null), (seq.Schema, seq.Name, seq.NativeType, seq.OwnerTable, seq.OwnerColumn));

        var name = Column(schema, "cities", "name");
        Assert.Equal(("varchar(40)", "SQL_Latin1_General_CP1_CI_AS"), (name.NativeType, name.Collation));
        Assert.Equal("SQL_Latin1_General_CP1_CI_AS", Column(schema, "cities", "code").Collation);
        Assert.Equal(["code"], Table(schema, "cities").PrimaryKey);
        Assert.Contains(Table(schema, "cities").Indexes, i => i.Unique && i.Columns.SequenceEqual(["name"]));
        var item = Column(schema, "seq_items", "item_id");
        Assert.Equal((false, null), (item.IsIdentity, item.Default));
        Assert.Equal(["stock_seq"], schema.Sequences.Select(s => s.Name).ToArray());
    }

    [SqlServerFact]
    public void A_named_second_schema_is_read_on_request_only()
    {
        using var db = Fixture();
        var other = "o_" + Guid.NewGuid().ToString("N");
        using var c = db.Open();
        try
        {
            Run(c, $"CREATE SCHEMA [{other}]");
            Run(c, $"CREATE TABLE [{other}].remote (id int PRIMARY KEY, order_id int REFERENCES [{db.Name}].[Orders] ([OrderID]))");

            Assert.DoesNotContain(db.Provider.Introspector.Read(c).Tables, t => t.Name == "remote");

            var both = db.Provider.Introspector.Read(c, new SchemaFilter([other, db.Name], ["remote", "Orders"]));
            Assert.Equal([(other, "remote"), (db.Name, "Orders")], both.Tables.Select(t => (t.Schema, t.Name)).OrderBy(t => t.Item1 == other ? 0 : 1).ToArray());
            var fk = Assert.Single(both.Tables.Single(t => t.Name == "remote").ForeignKeys);
            Assert.Equal((db.Name, "Orders", "OrderID"), (fk.TargetSchema, fk.TargetTable, fk.TargetColumns.Single()));
            Assert.Equal(["remote"], db.Provider.Introspector.Read(c, new SchemaFilter([other])).Tables.Select(t => t.Name).ToArray());
        }
        finally
        {
            Run(c, $"DROP TABLE IF EXISTS [{other}].remote");
            Run(c, $"DROP SCHEMA IF EXISTS [{other}]");
        }
    }

    [SqlServerFact]
    public void Reading_writes_nothing()
    {
        using var db = Fixture(extras: true);
        string Snapshot(DbConnection c) => string.Join("|", new[] { "SELECT COUNT(*) FROM stock", "SELECT COUNT(*) FROM stock_audit", "SELECT COUNT(*) FROM products",
                "SELECT COUNT(*) FROM [Orders]", "SELECT COUNT(*) FROM sys.objects WHERE schema_id = SCHEMA_ID()",
                "SELECT CHECKSUM_AGG(CHECKSUM(name, CONVERT(varchar(30), modify_date, 126))) FROM sys.objects WHERE schema_id = SCHEMA_ID()" }
            .Select(sql => Convert.ToString(Scalar(c, sql), System.Globalization.CultureInfo.InvariantCulture)));
        using var c = db.Open();
        var before = Snapshot(c);
        for (var i = 0; i < 2; i++) db.Provider.Introspector.Read(c);
        Assert.Equal(before, Snapshot(c));
    }

    [SqlServerFact]
    public void Read_only_session_returns_the_schema()
    {
        using var db = Fixture();
        DatabaseSchema schema;
        using (var session = db.Provider.OpenReadOnlySession())
            schema = db.Provider.Introspector.Read(session.Connection, null, session.Transaction);
        Assert.Equal(10, schema.Tables.Count);
        using var c = db.Open();
        Assert.Equal(6L, Convert.ToInt64(Scalar(c, "SELECT COUNT(*) FROM products")));
    }
}
