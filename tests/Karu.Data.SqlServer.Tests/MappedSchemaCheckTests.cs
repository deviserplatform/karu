using System.Data.Common;
using Karu.Data.Migrations;
using Karu.Metamodel;
using Karu.Model;
using static Karu.Data.SqlServer.Tests.TestSupport;

namespace Karu.Data.SqlServer.Tests;

/// <summary>add-sqlserver-existing-databases task group 3: the mapped schema check on SQL Server, over the legacy-orders
/// fixture (<c>fixtures/sqlserver.sql</c>) with the SQL Server form of the sample's storage file (design D2) and over the extras
/// fixture. Each case loads the script (without its rows), breaks it with a text edit of the script or of the model files, and
/// reads the findings. Messages are asserted exactly.</summary>
public class MappedSchemaCheckTests
{
    private const string Dialect = "sqlserver";
    private const string Storage = "infra/storage/sales.yaml";
    private const string Sales = "features/sales/sales.app.yaml";
    private const string DataSources = "infra/datasources.yaml";
    private const string SqliteDefault = "default: { dialect: sqlite, file: data/legacy-orders.db }";
    private const string SqlServerDefault = "default: { dialect: sqlserver, connectionEnv: KARU_SQLSERVER_CONNECTION, platformSchema: karu_platform }";

    private static string Edit(string text, string old, string @new) =>
        text.Contains(old, StringComparison.Ordinal) ? text.Replace(old, @new, StringComparison.Ordinal)
            : throw new InvalidOperationException("edit target not found: " + old);

    /// <summary>A temporary copy of the sample (SQL Server storage form unless <c>unchanged</c>, a SQL Server default data
    /// source) and a test schema holding the fixture.</summary>
    private sealed class Case : IDisposable
    {
        private readonly string _folder;
        private readonly TestDb _db = new();
        public AppModel Model { get; }

        public Case(IEnumerable<(string Old, string New)>? sql = null, IEnumerable<(string File, string Old, string New)>? yaml = null,
            string? after = null, bool unchanged = false, bool extras = false)
        {
            _folder = SqlServerSampleStorage.CopyToTemp();
            try
            {
                if (unchanged)
                    File.Copy(Path.Combine(SqlServerSampleStorage.SampleFolder, Storage), Path.Combine(_folder, Storage), true);
                var datasources = Path.Combine(_folder, DataSources);
                File.WriteAllText(datasources, Edit(File.ReadAllText(datasources), SqliteDefault, SqlServerDefault));
                foreach (var (file, old, @new) in yaml ?? [])
                {
                    var path = Path.Combine(_folder, file);
                    File.WriteAllText(path, Edit(File.ReadAllText(path), old, @new));
                }
                var result = MetamodelBuilder.Build(_folder);
                Model = result.Model ?? throw new InvalidOperationException(string.Join("\n", result.Diagnostics));

                var script = File.ReadAllText(SqlServerLegacyFixtures.OrdersPath);
                script = script[..script.IndexOf("-- Identity keys", StringComparison.Ordinal)];
                foreach (var (old, @new) in sql ?? []) script = Edit(script, old, @new);
                using var c = Open();
                Run(c, script);
                if (extras) SqlServerLegacyFixtures.LoadExtras(c);
                if (after != null) Run(c, after);
            }
            catch { Dispose(); throw; }
        }

        private static void Run(DbConnection c, string script)
        {
            foreach (var batch in new SqlServerMigrationSessionSql().Batches(script)) Exec(c, batch);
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
            if (_folder != null && Directory.Exists(_folder)) Directory.Delete(_folder, true);
        }
    }

    private static MappedSchemaFinding One(IEnumerable<MappedSchemaFinding> findings, MappedSchemaSeverity severity, string column) =>
        Assert.Single(findings, f => f.Severity == severity && f.Column == column);

    private static void NoErrors(IEnumerable<MappedSchemaFinding> findings) =>
        Assert.DoesNotContain(findings, f => f.Severity == MappedSchemaSeverity.Error);

    private static string NoZone(string entity, string column, string table, string native, string @base) =>
        $"{entity}: {column} of {table} is {native} and has no time zone; the mapping must declare `type: {@base}` in a storage file with `dialect: sqlserver`";

    // ---- the sample's storage form ------------------------------------------------------------------------------------

    [Fact]
    public void The_storage_form_replaces_the_dialect_once_and_the_type_three_times()
    {
        var committed = File.ReadAllText(Path.Combine(SqlServerSampleStorage.SampleFolder, Storage));
        Assert.Equal(1, committed.Split(SqlServerSampleStorage.DialectFrom).Length - 1);
        Assert.Equal(3, committed.Split(SqlServerSampleStorage.TimestampFrom).Length - 1);
        var form = SqlServerSampleStorage.Form(committed);
        Assert.Equal(1, form.Split(SqlServerSampleStorage.DialectTo).Length - 1);
        Assert.Equal(3, form.Split(SqlServerSampleStorage.TimestampTo).Length - 1);
        Assert.DoesNotContain(SqlServerSampleStorage.DialectFrom, form);
        Assert.DoesNotContain(SqlServerSampleStorage.TimestampFrom, form);
        Assert.Throws<InvalidOperationException>(() => SqlServerSampleStorage.Form(committed.Remove(committed.IndexOf(SqlServerSampleStorage.TimestampFrom, StringComparison.Ordinal), SqlServerSampleStorage.TimestampFrom.Length)));
        Assert.Throws<InvalidOperationException>(() => SqlServerSampleStorage.Form(committed + "\n# dialect: postgresql"));
    }

    [Fact]
    public void The_storage_form_is_a_temporary_copy_and_the_sample_is_unchanged()
    {
        var before = File.ReadAllText(Path.Combine(SqlServerSampleStorage.SampleFolder, Storage));
        var folder = SqlServerSampleStorage.CopyToTemp();
        try
        {
            var copy = File.ReadAllText(Path.Combine(folder, Storage));
            Assert.Contains("dialect: sqlserver", copy);
            Assert.NotEqual(before, copy);
            Assert.True(File.Exists(Path.Combine(folder, "fixtures", "sqlserver.sql")));
        }
        finally { Directory.Delete(folder, true); }
        Assert.Equal(before, File.ReadAllText(Path.Combine(SqlServerSampleStorage.SampleFolder, Storage)));
    }

    // ---- date-time columns without a time zone -------------------------------------------------------------------------

    [SqlServerFact]
    public void Undeclared_datetime2_column()
    {
        using var c = new Case(yaml: [(Storage, "orderDate: { column: OrderDate, type: datetime2 }", "orderDate: OrderDate")]);
        var findings = c.Run();
        var f = One(findings, MappedSchemaSeverity.Error, "OrderDate");
        Assert.Equal(("Sales.Order", "Orders"), (f.Entity, f.Table));
        Assert.Equal(NoZone("Sales.Order", "OrderDate", "Orders", "datetime2(3)", "datetime2"), f.Message);
        Assert.Single(findings, x => x.Severity == MappedSchemaSeverity.Error);
    }

    [SqlServerTheory]
    [InlineData("datetime", "datetime")]
    [InlineData("smalldatetime", "smalldatetime")]
    public void Undeclared_datetime_and_smalldatetime_columns_name_their_own_type(string columnType, string @base)
    {
        using var c = new Case(sql: [("[OrderDate]   datetime2(3) NOT NULL", $"[OrderDate]   {columnType} NOT NULL")],
            yaml: [(Storage, "orderDate: { column: OrderDate, type: datetime2 }", "orderDate: OrderDate")]);
        var f = One(c.Run(), MappedSchemaSeverity.Error, "OrderDate");
        Assert.Equal(NoZone("Sales.Order", "OrderDate", "Orders", columnType, @base), f.Message);
    }

    [SqlServerFact]
    public void Undeclared_timestamp_soft_delete_column()
    {
        using var c = new Case(yaml: [(Storage, "softDelete: { column: CancelledAt, kind: timestamp, type: datetime2 }", "softDelete: { column: CancelledAt, kind: timestamp }")]);
        var f = One(c.Run(), MappedSchemaSeverity.Error, "CancelledAt");
        Assert.Equal(NoZone("Sales.Order", "CancelledAt", "Orders", "datetime2(3)", "datetime2"), f.Message);
    }

    [SqlServerFact]
    public void A_datetimeoffset_column_needs_no_declaration()
    {
        using var c = new Case(sql: [("[OrderDate]   datetime2(3) NOT NULL", "[OrderDate]   datetimeoffset(3) NOT NULL")],
            yaml: [(Storage, "orderDate: { column: OrderDate, type: datetime2 }", "orderDate: OrderDate")]);
        Assert.Empty(c.Run());
    }

    [SqlServerFact]
    public void A_declared_type_with_a_size_counts()
    {
        using var c = new Case(yaml: [(Storage, "orderDate: { column: OrderDate, type: datetime2 }", "orderDate: { column: OrderDate, type: datetime2(3) }")]);
        Assert.Empty(c.Run());
    }

    [SqlServerFact]
    public void Unchanged_sample_on_SQL_Server()
    {
        using var c = new Case(unchanged: true);
        var errors = c.Run().Where(f => f.Severity == MappedSchemaSeverity.Error).Select(f => f.ToString()).ToList();
        Assert.Equal(
        [
            "error Sales.Order Orders.OrderDate: " + NoZone("Sales.Order", "OrderDate", "Orders", "datetime2(3)", "datetime2"),
            "error Sales.Order Orders.CancelledAt: " + NoZone("Sales.Order", "CancelledAt", "Orders", "datetime2(3)", "datetime2"),
            "error Sales.OrderDetail order_details.removed_at: " + NoZone("Sales.OrderDetail", "removed_at", "order_details", "datetime2(3)", "datetime2"),
        ], errors.OrderBy(e => e.Contains("OrderDetail") ? 2 : e.Contains("CancelledAt") ? 1 : 0).ToList());
        Assert.Equal(3, errors.Count);
    }

    [SqlServerFact]
    public void Declared_timestamp_on_SQL_Server()
    {
        using var c = new Case(yaml: [(Storage, "orderDate: { column: OrderDate, type: datetime2 }", "orderDate: { column: OrderDate, type: timestamp }")]);
        var f = One(c.Run(), MappedSchemaSeverity.Error, "OrderDate");
        Assert.Equal(("Sales.Order", "Orders"), (f.Entity, f.Table));
        Assert.Equal("Sales.Order: the declared type of OrderDate is timestamp but the column of Orders is datetime2(3)", f.Message);
    }

    // ---- SQL Server types, aliases, keys and sequences -------------------------------------------------------------------

    [SqlServerFact]
    public void Declared_type_differs_on_SQL_Server()
    {
        using var c = new Case(yaml: [(Storage, "customerCode: { column: CustomerCode, type: char(8) }", "customerCode: { column: CustomerCode, type: nchar(8) }")]);
        var f = One(c.Run(), MappedSchemaSeverity.Error, "CustomerCode");
        Assert.Equal("Sales.Customer: the declared type of CustomerCode is nchar(8) but the column of Customers is char(8)", f.Message);
    }

    [SqlServerFact]
    public void A_declared_size_that_differs_is_an_error()
    {
        using var c = new Case(yaml: [(Storage, "customerCode: { column: CustomerCode, type: char(8) }", "customerCode: { column: CustomerCode, type: char(10) }")]);
        var f = One(c.Run(), MappedSchemaSeverity.Error, "CustomerCode");
        Assert.Equal("Sales.Customer: the declared type of CustomerCode is char(10) but the column of Customers is char(8)", f.Message);
    }

    [SqlServerFact]
    public void Fixture_matches_the_sample()
    {
        using var c = new Case();
        Assert.Empty(c.Run());
    }

    [SqlServerFact]
    public void Fixture_with_uuid_and_string_keys()
    {
        using var c = new Case();
        var findings = c.Run();
        NoErrors(findings);
        Assert.DoesNotContain(findings, f => f.Entity is "Sales.Shipper" or "Sales.Territory");
    }

    [SqlServerFact]
    public void Customers_mapped_against_a_table_in_another_case()
    {
        using var c = new Case(yaml: [(Storage, "table: Customers", "table: customers")]);
        var findings = c.Run();
        Assert.Empty(findings);
    }

    [SqlServerFact]
    public void SQL_Server_identity()
    {
        using var c = new Case();
        var findings = c.Run();
        Assert.DoesNotContain(findings, f => f.Entity is "Sales.OrderItem" or "Sales.Order" or "Sales.Customer");
        Assert.Empty(findings);
    }

    [SqlServerFact]
    public void Identity_expected()
    {
        using var c = new Case(sql: [("order_item_id int IDENTITY(1,1) PRIMARY KEY,", "order_item_id int PRIMARY KEY,")]);
        var f = One(c.Run(), MappedSchemaSeverity.Error, "order_item_id");
        Assert.Equal("Sales.OrderItem: generate is identity but the database does not generate the key order_item_id of order_items; it has no identity or serial column", f.Message);
    }

    private static readonly (string File, string Old, string New)[] SequenceKey =
    [
        (Storage, "id: { column: order_item_id, generate: identity }", "id: { column: order_item_id, generate: { sequence: employee_seq } }"),
    ];

    [SqlServerFact]
    public void Missing_sequence()
    {
        using var c = new Case(yaml: SequenceKey);
        var f = One(c.Run(), MappedSchemaSeverity.Error, "order_item_id");
        Assert.Equal("Sales.OrderItem", f.Entity);
        Assert.Equal("Sales.OrderItem: the sequence employee_seq of key column order_item_id does not exist in the database", f.Message);
    }

    [SqlServerFact]
    public void Existing_sequence_is_found()
    {
        using var c = new Case(yaml: SequenceKey, after: "CREATE SEQUENCE employee_seq");
        Assert.Empty(c.Run());
    }

    [SqlServerFact]
    public void A_sequence_is_found_in_the_default_schema_in_any_case()
    {
        using var c = new Case(yaml: [(Storage, "id: { column: order_item_id, generate: identity }", "id: { column: order_item_id, generate: { sequence: STOCK_SEQ } }")], extras: true);
        Assert.DoesNotContain(c.Run(), f => f.Column == "order_item_id");
    }

    // ---- the checks that were PostgreSQL's, on SQL Server ----------------------------------------------------------------

    [SqlServerFact]
    public void Missing_column()
    {
        using var c = new Case(sql: [("[ShipCity]    varchar(30) COLLATE Latin1_General_100_BIN2,", "")]);
        var f = One(c.Run(), MappedSchemaSeverity.Error, "ShipCity");
        Assert.Equal(("Sales.Order", "Orders"), (f.Entity, f.Table));
        Assert.Equal("Sales.Order: column ShipCity of Orders (field shipCity) does not exist", f.Message);
    }

    [SqlServerFact]
    public void Missing_table()
    {
        using var c = new Case(after: "DROP VIEW product_sales; DROP TABLE order_items");
        var f = Assert.Single(c.Run(), x => x.Severity == MappedSchemaSeverity.Error && x.Entity == "Sales.OrderItem" && x.Table == "order_items" && x.Column == null);
        Assert.Contains("does not exist in the database", f.Message);
    }

    [SqlServerFact]
    public void Incompatible_type()
    {
        using var c = new Case(sql: [("unit_price   decimal(10,2) NOT NULL DEFAULT 0", "unit_price   varchar(20) NOT NULL DEFAULT '0'")]);
        var f = One(c.Run(), MappedSchemaSeverity.Error, "unit_price");
        Assert.Equal("Sales.Product", f.Entity);
        Assert.Equal("Sales.Product: the column unit_price of products is text and field unitPrice is decimal", f.Message);
    }

    [SqlServerFact]
    public void Shorter_text_column()
    {
        using var c = new Case(sql: [("[CompanyName] varchar(40) COLLATE Latin1_General_100_BIN2 NOT NULL", "[CompanyName] varchar(30) COLLATE Latin1_General_100_BIN2 NOT NULL")]);
        var findings = c.Run();
        var f = One(findings, MappedSchemaSeverity.Warning, "CompanyName");
        Assert.Contains("values longer than 30 characters cannot be stored", f.Message);
        NoErrors(findings);
    }

    [SqlServerFact]
    public void Optional_field_on_a_not_null_column()
    {
        using var c = new Case(yaml: [(Sales, "companyName: { type: string, required: true, max: 40 }", "companyName: { type: string, max: 40 }")]);
        var f = One(c.Run(), MappedSchemaSeverity.Error, "CompanyName");
        Assert.Contains("companyName", f.Message);
        Assert.Contains("NOT NULL", f.Message);
    }

    [SqlServerFact]
    public void Required_field_on_a_nullable_column()
    {
        using var c = new Case(yaml: [(Sales, "contactName: { type: string, max: 30 }", "contactName: { type: string, required: true, max: 30 }")]);
        var findings = c.Run();
        Assert.Contains("contactName", One(findings, MappedSchemaSeverity.Warning, "ContactName").Message);
        NoErrors(findings);
    }

    [SqlServerFact]
    public void Key_is_not_unique()
    {
        using var c = new Case(sql: [("order_item_id int IDENTITY(1,1) PRIMARY KEY,", "order_item_id int IDENTITY(1,1),")]);
        var f = Assert.Single(c.Run(), x => x.Message.Contains("does not identify one row"));
        Assert.Equal((MappedSchemaSeverity.Error, "Sales.OrderItem", "order_item_id"), (f.Severity, f.Entity, f.Column));
    }

    [SqlServerFact]
    public void Foreign_key_to_another_table()
    {
        using var c = new Case(sql: [("[CustomerID]  int NOT NULL REFERENCES [Customers] ([CustomerID]),", "[CustomerID]  int NOT NULL REFERENCES employees (employee_id),")]);
        var f = One(c.Run(), MappedSchemaSeverity.Error, "CustomerID");
        Assert.Equal("Sales.Order: reference customer targets Customers but the foreign key on CustomerID of Orders points at employees", f.Message);
    }

    [SqlServerFact]
    public void Missing_foreign_key()
    {
        using var c = new Case(sql: [("[EmployeeID]  int REFERENCES employees (employee_id),", "[EmployeeID]  int,")]);
        var findings = c.Run();
        Assert.Contains("employee", One(findings, MappedSchemaSeverity.Warning, "EmployeeID").Message);
        NoErrors(findings);
    }

    [SqlServerFact]
    public void Required_unmapped_column()
    {
        using var c = new Case(sql: [("[RowVersion]  int NOT NULL DEFAULT 1,", "[RowVersion]  int NOT NULL DEFAULT 1,\n    [Region] varchar(20) NOT NULL,")]);
        var f = One(c.Run(), MappedSchemaSeverity.Error, "Region");
        Assert.Equal("Sales.Customer", f.Entity);
        Assert.Equal("Sales.Customer: creates would fail because column Region of Customers is required (NOT NULL without a default) and is neither mapped nor ignored", f.Message);
    }

    [SqlServerFact]
    public void Ignored_column_is_not_reported()
    {
        using var c = new Case();
        var findings = c.Run();
        Assert.DoesNotContain(findings, x => x.Column == "RowVersion");
        Assert.Empty(findings);
    }

    [SqlServerFact]
    public void Unmapped_optional_column_is_a_note()
    {
        using var c = new Case(after: "ALTER TABLE [Customers] ADD [Nickname] varchar(20)");
        var findings = c.Run();
        Assert.Equal("Sales.Customer", One(findings, MappedSchemaSeverity.Note, "Nickname").Entity);
        NoErrors(findings);
    }

    [SqlServerFact]
    public void Writable_entity_on_a_view()
    {
        using var c = new Case(yaml: [(Storage, "      unitsSold: units_sold\n    readOnly: true", "      unitsSold: units_sold")]);
        var f = Assert.Single(c.Run(), x => x.Severity == MappedSchemaSeverity.Warning && x.Entity == "Sales.ProductSales");
        Assert.Null(f.Column);
        Assert.Equal("Sales.ProductSales is writable but product_sales is a view; mark it readOnly", f.Message);
    }

    [SqlServerFact]
    public void Flag_column_of_the_wrong_type()
    {
        using var c = new Case(sql: [("is_deleted   bit NOT NULL DEFAULT 0", "is_deleted   varchar(5) NOT NULL DEFAULT ''")]);
        var f = One(c.Run(), MappedSchemaSeverity.Error, "is_deleted");
        Assert.Equal("Sales.Product: a flag column must be boolean but column is_deleted of products is text", f.Message);
    }

    [SqlServerFact]
    public void Timestamp_soft_delete_column_of_the_wrong_type()
    {
        using var c = new Case(sql: [("[CancelledAt] datetime2(3)", "[CancelledAt] varchar(30)")]);
        var f = One(c.Run(), MappedSchemaSeverity.Error, "CancelledAt");
        Assert.Equal("Sales.Order: a timestamp column must be datetime but column CancelledAt of Orders is text", f.Message);
    }

    [SqlServerFact]
    public void Model_without_mapped_entities_does_not_read_the_schema()
    {
        using var db = new TestDb();
        var connection = db.Open();
        connection.Close(); // a read of the schema would throw on the closed connection
        Assert.Empty(MappedSchemaCheck.Check(Catalogue(), db.Provider, connection, Dialect));
    }

    [Fact]
    public void An_unknown_dialect_is_refused()
    {
        using var c = new Case();
        using var connection = c.Open();
        var e = Assert.Throws<ArgumentException>(() => MappedSchemaCheck.Check(c.Model, c.Provider, connection, "mysql"));
        Assert.Equal("dialect", e.ParamName);
        Assert.StartsWith("Unknown dialect 'mysql'.", e.Message);
    }

    // ---- generated columns (extras fixture, entities built in code) --------------------------------------------------------

    private static EntityStorage StockStorage(bool readOnly, IReadOnlyList<string>? ignore = null) =>
        new(StorageMode.Mapped, null, KeyGeneration.Identity, null, SoftDeleteDef.None, DeleteMode.Hard, readOnly, ignore ?? [], Dialect);

    private static FieldDef Col(string name, string column, FieldType type, bool required = false) =>
        new(name, type, column, new Label(name, name), required: required, mapped: true);

    private static EntityDef Stock(bool readOnly, params FieldDef[] fields) =>
        new("sales", "Stock", [Col("qty", "qty", FieldType.Int, required: true), .. fields], storage: StockStorage(readOnly), table: "stock",
            id: FieldDef.ForMappedId("stock_id"));

    private static List<MappedSchemaFinding> RunStock(EntityDef entity)
    {
        using var db = new TestDb();
        using var c = db.Open();
        SqlServerLegacyFixtures.LoadExtras(c);
        var model = new AppModel("shop", "Shop", [new FeatureDef("sales", "Sales", [entity])], [new DataSourceDef("default", Dialect, null)]);
        return [.. MappedSchemaCheck.Check(model, db.Provider, c, Dialect)];
    }

    [SqlServerFact]
    public void Writable_field_on_a_computed_column()
    {
        var findings = RunStock(Stock(false, Col("total", "Total", FieldType.Decimal)));
        var f = One(findings, MappedSchemaSeverity.Error, "Total");
        Assert.Equal(("Sales.Stock", "stock"), (f.Entity, f.Table));
        Assert.Equal("Sales.Stock: Total of stock is generated by the database and cannot be written; map it on a `readOnly` entity or list it in `ignore`", f.Message);
        Assert.Single(findings, x => x.Severity == MappedSchemaSeverity.Error);
    }

    [SqlServerFact]
    public void Writable_field_on_a_rowversion_column_is_refused()
    {
        var findings = RunStock(Stock(false, Col("version", "Version", FieldType.String)));
        Assert.Contains(findings, f => f.Severity == MappedSchemaSeverity.Error && f.Column == "Version"
            && f.Message == "Sales.Stock: Version of stock is generated by the database and cannot be written; map it on a `readOnly` entity or list it in `ignore`");
    }

    [SqlServerFact]
    public void Writable_entity_with_a_generated_column_in_ignore_reports_nothing_about_it()
    {
        var entity = new EntityDef("sales", "Stock", [Col("qty", "qty", FieldType.Int, required: true)],
            storage: StockStorage(false, ["Total", "Version"]), table: "stock", id: FieldDef.ForMappedId("stock_id"));
        var findings = RunStock(entity);
        Assert.DoesNotContain(findings, x => x.Column is "Total" or "Version");
        NoErrors(findings);
    }

    [SqlServerFact]
    public void Read_only_entity_on_a_computed_column()
    {
        var findings = RunStock(Stock(true, Col("total", "Total", FieldType.Decimal), Col("version", "Version", FieldType.String)));
        Assert.DoesNotContain(findings, x => x.Column is "Total");
        Assert.DoesNotContain(findings, x => x.Message.Contains("generated by the database"));
    }

    [SqlServerFact]
    public void Unmapped_rowversion_column()
    {
        var findings = RunStock(Stock(false));
        Assert.DoesNotContain(findings, x => x.Column is "Version" or "Total");
        NoErrors(findings);
    }

    [SqlServerFact]
    public void An_optional_field_on_a_computed_column_of_a_read_only_entity_is_not_reported_as_not_null()
    {
        var findings = RunStock(Stock(true, Col("total", "Total", FieldType.Decimal)));
        NoErrors(findings);
    }

    // ---- SQL Server type families ---------------------------------------------------------------------------------------

    private static List<MappedSchemaFinding> RunFamilies(string table, params FieldDef[] fields)
    {
        using var db = new TestDb();
        using var c = db.Open();
        Exec(c, "CREATE TABLE families (id int IDENTITY(1,1) PRIMARY KEY, small tinyint NOT NULL, amount money, flag bit, body nvarchar(max), plain int, ratio numeric(10,2))");
        var entity = new EntityDef("sales", "Family", fields, storage: StockStorage(false), table: table, id: FieldDef.ForMappedId("id"));
        var model = new AppModel("shop", "Shop", [new FeatureDef("sales", "Sales", [entity])], [new DataSourceDef("default", Dialect, null)]);
        return [.. MappedSchemaCheck.Check(model, db.Provider, c, Dialect)];
    }

    private static FieldDef Typed(string name, string column, FieldType type, string? declared, bool required = false) =>
        new(name, type, column, new Label(name, name), required: required, physicalType: declared, mapped: true);

    [SqlServerFact]
    public void SQL_Server_type_families()
    {
        var findings = RunFamilies("families",
            Typed("small", "small", FieldType.Int, "tinyint", required: true),
            Typed("amount", "amount", FieldType.Decimal, "money"),
            Typed("flag", "flag", FieldType.Bool, "bit"),
            Typed("body", "body", FieldType.String, "nvarchar(max)"));
        NoErrors(findings);
        Assert.DoesNotContain(findings, f => f.Severity == MappedSchemaSeverity.Warning);
    }

    [SqlServerFact]
    public void SQL_Server_type_families_without_a_declaration()
    {
        NoErrors(RunFamilies("families",
            Typed("small", "small", FieldType.Int, null, required: true), Typed("amount", "amount", FieldType.Decimal, null),
            Typed("flag", "flag", FieldType.Bool, null), Typed("body", "body", FieldType.String, null)));
    }

    [SqlServerFact]
    public void SQL_Server_aliases_resolve_to_the_column_type()
    {
        var findings = RunFamilies("families", Typed("plain", "plain", FieldType.Int, "integer"), Typed("ratio", "ratio", FieldType.Decimal, "numeric(10,2)"),
            Typed("body", "body", FieldType.String, "NVARCHAR(MAX)"));
        Assert.DoesNotContain(findings, f => f.Severity == MappedSchemaSeverity.Error && f.Column is "plain" or "ratio" or "body");
    }

    [SqlServerFact]
    public void A_declared_max_does_not_match_a_sized_column()
    {
        var findings = RunFamilies("families", Typed("body", "body", FieldType.String, "nvarchar(100)"));
        Assert.Equal("Sales.Family: the declared type of body is nvarchar(100) but the column of families is nvarchar(max)", One(findings, MappedSchemaSeverity.Error, "body").Message);
    }

    [SqlServerFact]
    public void A_text_column_for_a_boolean_field_is_an_error_on_SQL_Server()
    {
        var findings = RunFamilies("families", Typed("body", "body", FieldType.Bool, null));
        Assert.Equal("Sales.Family: the column body of families is text and field body is bool", One(findings, MappedSchemaSeverity.Error, "body").Message);
    }

    [SqlServerFact]
    public void An_integer_column_for_a_boolean_field_is_an_error_on_SQL_Server()
    {
        var findings = RunFamilies("families", Typed("plain", "plain", FieldType.Bool, null));
        Assert.Equal("Sales.Family: the column plain of families is integer and field plain is bool", One(findings, MappedSchemaSeverity.Error, "plain").Message);
    }
}
