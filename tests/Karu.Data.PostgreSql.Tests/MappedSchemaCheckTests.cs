using System.Data.Common;
using Karu.Data.Migrations;
using Karu.Metamodel;
using Karu.Model;
using static Karu.Data.PostgreSql.Tests.TestSupport;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>Task 9: the mapped schema check on the legacy-orders sample (add-storage-mapping design D13). Each case loads the
/// fixture script (without its rows), breaks it with a text edit of the script or of the model files, and reads the findings.</summary>
public class MappedSchemaCheckTests
{
    private const string Dialect = "postgresql";

    private static string Sample => Path.Combine(RepoRoot(), "samples", "legacy-orders");

    private static string Edit(string text, string old, string @new) =>
        text.Contains(old, StringComparison.Ordinal) ? text.Replace(old, @new, StringComparison.Ordinal)
            : throw new InvalidOperationException("edit target not found: " + old);

    private sealed class Case : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "karu-msc-" + Guid.NewGuid().ToString("N"));
        private readonly PgSchema _db = new();
        public AppModel Model { get; }

        public Case(IEnumerable<(string Old, string New)>? sql = null, IEnumerable<(string File, string Old, string New)>? yaml = null,
            string? after = null)
        {
            CopyDirectory(Sample, _folder);
            foreach (var (file, old, @new) in yaml ?? [])
            {
                var path = Path.Combine(_folder, file);
                File.WriteAllText(path, Edit(File.ReadAllText(path), old, @new));
            }
            var result = MetamodelBuilder.Build(_folder);
            Model = result.Model ?? throw new InvalidOperationException(string.Join("\n", result.Diagnostics));

            var script = File.ReadAllText(Path.Combine(Sample, "fixtures", "postgresql.sql"));
            script = script[..script.IndexOf("-- Identity keys", StringComparison.Ordinal)];
            foreach (var (old, @new) in sql ?? []) script = Edit(script, old, @new);
            using var c = Open();
            Exec(c, script);
            if (after != null) Exec(c, after);
        }

        public DbConnection Open() => _db.Open();
        public Karu.Data.Dialect.IDialectProvider Provider => _db.Provider;

        public IReadOnlyList<MappedSchemaFinding> Run()
        {
            using var c = Open();
            return MappedSchemaCheck.Check(Model, Provider, c, Dialect);
        }

        public void Dispose()
        {
            _db.Dispose();
            if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        }

        private static void CopyDirectory(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
            foreach (var d in Directory.GetDirectories(from)) CopyDirectory(d, Path.Combine(to, Path.GetFileName(d)));
        }
    }

    private const string Storage = "infra/storage/sales.yaml";
    private const string Sales = "features/sales/sales.app.yaml";

    private static MappedSchemaFinding One(IEnumerable<MappedSchemaFinding> findings, MappedSchemaSeverity severity, string column) =>
        Assert.Single(findings, f => f.Severity == severity && f.Column == column);

    private static void NoErrors(IEnumerable<MappedSchemaFinding> findings) =>
        Assert.DoesNotContain(findings, f => f.Severity == MappedSchemaSeverity.Error);

    [PostgresFact]
    public void Missing_column()
    {
        using var c = new Case(sql: [("\"ShipCity\"    varchar(30) COLLATE \"C\",", "")]);
        var findings = c.Run();
        var f = One(findings, MappedSchemaSeverity.Error, "ShipCity");
        Assert.Equal(("Sales.Order", "Orders"), (f.Entity, f.Table));
        Assert.Contains("ShipCity", f.Message);
    }

    [PostgresFact]
    public void Missing_table()
    {
        using var c = new Case(after: "DROP VIEW product_sales; DROP TABLE order_items");
        var findings = c.Run();
        Assert.Contains(findings, f => f.Severity == MappedSchemaSeverity.Error && f.Entity == "Sales.OrderItem" && f.Table == "order_items" && f.Column == null);
    }

    [PostgresFact]
    public void Incompatible_type()
    {
        using var c = new Case(sql: [("unit_price   numeric(10,2) NOT NULL DEFAULT 0", "unit_price   varchar(20) NOT NULL DEFAULT '0'")]);
        var findings = c.Run();
        var f = One(findings, MappedSchemaSeverity.Error, "unit_price");
        Assert.Equal("Sales.Product", f.Entity);
        Assert.Contains("is text and field unitPrice is decimal", f.Message);
    }

    [PostgresFact]
    public void Shorter_text_column()
    {
        using var c = new Case(sql: [("\"CompanyName\" varchar(40) COLLATE \"C\" NOT NULL", "\"CompanyName\" varchar(30) COLLATE \"C\" NOT NULL")]);
        var findings = c.Run();
        var f = One(findings, MappedSchemaSeverity.Warning, "CompanyName");
        Assert.Contains("values longer than 30 characters cannot be stored", f.Message);
        NoErrors(findings);
    }

    [PostgresFact]
    public void Optional_field_on_a_not_null_column()
    {
        using var c = new Case(yaml: [(Sales, "companyName: { type: string, required: true, max: 40 }", "companyName: { type: string, max: 40 }")]);
        var findings = c.Run();
        var f = One(findings, MappedSchemaSeverity.Error, "CompanyName");
        Assert.Contains("companyName", f.Message);
        Assert.Contains("NOT NULL", f.Message);
    }

    [PostgresFact]
    public void Required_field_on_a_nullable_column()
    {
        using var c = new Case(yaml: [(Sales, "contactName: { type: string, max: 30 }", "contactName: { type: string, required: true, max: 30 }")]);
        var findings = c.Run();
        var f = One(findings, MappedSchemaSeverity.Warning, "ContactName");
        Assert.Contains("contactName", f.Message);
        NoErrors(findings);
    }

    [PostgresFact]
    public void Key_is_not_unique()
    {
        using var c = new Case(sql: [("order_item_id integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,", "order_item_id integer GENERATED BY DEFAULT AS IDENTITY,")]);
        var findings = c.Run();
        var f = Assert.Single(findings, x => x.Message.Contains("does not identify one row"));
        Assert.Equal((MappedSchemaSeverity.Error, "Sales.OrderItem", "order_item_id"), (f.Severity, f.Entity, f.Column));
    }

    [PostgresFact]
    public void Identity_expected()
    {
        using var c = new Case(sql: [("order_item_id integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY,", "order_item_id integer PRIMARY KEY,")]);
        var findings = c.Run();
        var f = One(findings, MappedSchemaSeverity.Error, "order_item_id");
        Assert.Contains("does not generate the key", f.Message);
    }

    [PostgresFact]
    public void Foreign_key_to_another_table()
    {
        using var c = new Case(sql: [("\"CustomerID\"  integer NOT NULL REFERENCES \"Customers\" (\"CustomerID\")", "\"CustomerID\"  integer NOT NULL REFERENCES employees (employee_id)")]);
        var findings = c.Run();
        var f = One(findings, MappedSchemaSeverity.Error, "CustomerID");
        Assert.Equal("Sales.Order", f.Entity);
        Assert.Contains("targets Customers but the foreign key", f.Message);
        Assert.Contains("employees", f.Message);
    }

    [PostgresFact]
    public void Missing_foreign_key()
    {
        using var c = new Case(sql: [("\"EmployeeID\"  integer REFERENCES employees (employee_id)", "\"EmployeeID\"  integer")]);
        var findings = c.Run();
        var f = One(findings, MappedSchemaSeverity.Warning, "EmployeeID");
        Assert.Contains("employee", f.Message);
        NoErrors(findings);
    }

    [PostgresFact]
    public void Required_unmapped_column()
    {
        using var c = new Case(sql: [("\"RowVersion\"  integer NOT NULL DEFAULT 1", "\"RowVersion\"  integer NOT NULL DEFAULT 1,\n    \"Region\" text NOT NULL")]);
        var findings = c.Run();
        var f = One(findings, MappedSchemaSeverity.Error, "Region");
        Assert.Equal("Sales.Customer", f.Entity);
        Assert.Contains("creates would fail", f.Message);
    }

    [PostgresFact]
    public void Ignored_column_is_not_reported()
    {
        using var c = new Case();
        var findings = c.Run();
        Assert.DoesNotContain(findings, x => x.Column == "RowVersion");
        Assert.Empty(findings);
    }

    [PostgresFact]
    public void Unmapped_optional_column_is_a_note()
    {
        using var c = new Case(after: "ALTER TABLE \"Customers\" ADD COLUMN \"Nickname\" text");
        var findings = c.Run();
        var f = One(findings, MappedSchemaSeverity.Note, "Nickname");
        Assert.Equal("Sales.Customer", f.Entity);
        NoErrors(findings);
    }

    [PostgresFact]
    public void Writable_entity_on_a_view()
    {
        using var c = new Case(yaml: [(Storage, "      unitsSold: units_sold\n    readOnly: true", "      unitsSold: units_sold")]);
        var findings = c.Run();
        var f = Assert.Single(findings, x => x.Severity == MappedSchemaSeverity.Warning && x.Entity == "Sales.ProductSales");
        Assert.Null(f.Column);
        Assert.Contains("writable but product_sales is a view", f.Message);
    }

    [PostgresFact]
    public void Flag_column_of_the_wrong_type()
    {
        using var c = new Case(sql: [("is_deleted   boolean NOT NULL DEFAULT false", "is_deleted   varchar(5) NOT NULL DEFAULT ''")]);
        var findings = c.Run();
        var f = One(findings, MappedSchemaSeverity.Error, "is_deleted");
        Assert.Equal("Sales.Product", f.Entity);
        Assert.Contains("flag column must be boolean", f.Message);
    }

    [PostgresFact]
    public void Timestamp_soft_delete_column_of_the_wrong_type()
    {
        using var c = new Case(sql: [("\"CancelledAt\" timestamp", "\"CancelledAt\" varchar(30)")]);
        var findings = c.Run();
        var f = One(findings, MappedSchemaSeverity.Error, "CancelledAt");
        Assert.Contains("timestamp column must be datetime", f.Message);
    }

    [PostgresFact]
    public void Declared_type_differs()
    {
        using var c = new Case(yaml: [(Storage, "orderDate: { column: OrderDate, type: timestamp }", "orderDate: { column: OrderDate, type: timestamptz }")]);
        var findings = c.Run();
        var f = One(findings, MappedSchemaSeverity.Error, "OrderDate");
        Assert.Equal("Sales.Order", f.Entity);
        Assert.Contains("declared type of OrderDate is timestamptz", f.Message);
        Assert.Contains("timestamp without time zone", f.Message);
    }

    [PostgresFact]
    public void Undeclared_timestamp_column()
    {
        using var c = new Case(yaml: [(Storage, "orderDate: { column: OrderDate, type: timestamp }", "orderDate: OrderDate")]);
        var findings = c.Run();
        var f = One(findings, MappedSchemaSeverity.Error, "OrderDate");
        Assert.Contains("has no time zone", f.Message);
        Assert.Contains("type: timestamp", f.Message);
    }

    [PostgresFact]
    public void Missing_sequence()
    {
        using var c = new Case(yaml: [(Storage, "id: { column: order_item_id, generate: identity }", "id: { column: order_item_id, generate: { sequence: employee_seq } }"), ("infra/datasources.yaml", "default: { dialect: sqlite, file: data/legacy-orders.db }", "default: { dialect: postgresql, connectionEnv: KARU_POSTGRES_CONNECTION }")]);
        var findings = c.Run();
        var f = One(findings, MappedSchemaSeverity.Error, "order_item_id");
        Assert.Equal("Sales.OrderItem", f.Entity);
        Assert.Contains("employee_seq", f.Message);
    }

    [PostgresFact]
    public void Existing_sequence_is_found()
    {
        using var c = new Case(yaml: [(Storage, "id: { column: order_item_id, generate: identity }", "id: { column: order_item_id, generate: { sequence: employee_seq } }"), ("infra/datasources.yaml", "default: { dialect: sqlite, file: data/legacy-orders.db }", "default: { dialect: postgresql, connectionEnv: KARU_POSTGRES_CONNECTION }")], after: "CREATE SEQUENCE employee_seq");
        var findings = c.Run();
        NoErrors(findings);
    }

    [PostgresFact]
    public void Fixture_matches_the_sample()
    {
        using var c = new Case();
        Assert.Empty(c.Run());
    }

    [PostgresFact]
    public void Model_without_mapped_entities_does_not_read_the_schema()
    {
        using var c = new Case();
        var connection = c.Open();
        connection.Close(); // a read of the schema would throw on the closed connection
        Assert.Empty(MappedSchemaCheck.Check(Catalogue(), c.Provider, connection, Dialect));
    }
}
