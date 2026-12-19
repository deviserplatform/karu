using Karu.Data.Migrations;
using Karu.Metamodel;
using static Karu.Data.SqlServer.Tests.TestSupport;

namespace Karu.Data.SqlServer.Tests;

/// <summary>add-sqlserver-existing-databases task 3.4 (mapped-schema-check "Key column types"): the check compares a mapped key
/// column and the reference columns with the key type, on SQL Server. Tables are created in a <see cref="TestDb"/> schema by each test.</summary>
public class MappedKeyTypeCheckTests
{
    private const string Dialect = "sqlserver";

    private static EntityStorage Storage(KeyGeneration key) =>
        new(StorageMode.Mapped, null, key, null, SoftDeleteDef.None, DeleteMode.Hard, false, [], null);

    private static EntityDef Keyed(string name, string table, string column, KeyType type, int? max = null)
    {
        var id = FieldDef.ForMappedId(column, null, type);
        var key = new KeyDef([id], KeySource.Declared, type, true, KeyGeneration.None, max);
        return new("sales", name, [Col("name", "Name", FieldType.String)],
            storage: Storage(key.Generation), table: table, id: id, key: key);
    }

    private static FieldDef Col(string name, string column, FieldType type, ReferenceTarget? target = null) =>
        new(name, type, column, new Label(name, name), required: false, target: target, mapped: true);

    private static EntityDef Order(KeyType targetKey) => new("sales", "Order",
        [Col("territory", "TerritoryCode", FieldType.Ref, new ReferenceTarget("Sales.Territory", "Territories", null, "TerritoryCode", Mapped: true, KeyType: targetKey))],
        storage: Storage(KeyGeneration.None), table: "Orders", id: FieldDef.ForMappedId("OrderID"));

    private static List<MappedSchemaFinding> Run(string sql, params EntityDef[] entities)
    {
        using var db = new TestDb();
        using var c = db.Open();
        Exec(c, sql);
        var model = new AppModel("shop", "Shop", [new FeatureDef("sales", "Sales", entities)], [new DataSourceDef("default", Dialect, null)]);
        return [.. MappedSchemaCheck.Check(model, db.Provider, c, Dialect)];
    }

    private static MappedSchemaFinding Error(IEnumerable<MappedSchemaFinding> findings, string column) =>
        Assert.Single(findings, f => f.Severity == MappedSchemaSeverity.Error && f.Column == column);

    private static void NoErrors(IEnumerable<MappedSchemaFinding> findings) => Assert.DoesNotContain(findings, f => f.Severity == MappedSchemaSeverity.Error);

    // ---- uuid keys ---------------------------------------------------------------------------------------------------

    [SqlServerFact]
    public void A_uuid_key_on_a_uniqueidentifier_column_has_no_error()
    {
        NoErrors(Run("CREATE TABLE Shippers (ShipperId uniqueidentifier PRIMARY KEY, Name nvarchar(40))", Keyed("Shipper", "Shippers", "ShipperId", KeyType.Uuid)));
    }

    [SqlServerTheory]
    [InlineData("nvarchar(36)")]
    [InlineData("varchar(36)")]
    [InlineData("char(36)")]
    [InlineData("nchar(36)")]
    public void A_uuid_key_on_a_text_column_is_an_error_saying_it_needs_a_uniqueidentifier_column(string columnType)
    {
        var findings = Run($"CREATE TABLE Shippers (ShipperId {columnType} PRIMARY KEY, Name nvarchar(40))", Keyed("Shipper", "Shippers", "ShipperId", KeyType.Uuid));
        var error = Error(findings, "ShipperId");
        Assert.Equal(("Sales.Shipper", "Shippers"), (error.Entity, error.Table));
        Assert.Equal("Sales.Shipper: a uuid key needs a uniqueidentifier column but column ShipperId of Shippers is text", error.Message);
    }

    [SqlServerFact]
    public void A_uuid_key_on_an_integer_column_is_an_error()
    {
        var findings = Run("CREATE TABLE Shippers (ShipperId bigint PRIMARY KEY, Name nvarchar(40))", Keyed("Shipper", "Shippers", "ShipperId", KeyType.Uuid));
        Assert.Equal("Sales.Shipper: a uuid key needs a uniqueidentifier column but column ShipperId of Shippers is integer", Error(findings, "ShipperId").Message);
    }

    // ---- string keys -------------------------------------------------------------------------------------------------

    [SqlServerFact]
    public void A_string_key_longer_than_the_column_is_an_error_naming_both_lengths()
    {
        var findings = Run("CREATE TABLE Territories (TerritoryCode varchar(10) PRIMARY KEY, Name nvarchar(40))",
            Keyed("Territory", "Territories", "TerritoryCode", KeyType.String, max: 20));
        Assert.Equal("Sales.Territory: key column TerritoryCode of Territories holds at most 10 characters but the key allows 20", Error(findings, "TerritoryCode").Message);
    }

    [SqlServerTheory]
    [InlineData("varchar(20)")]
    [InlineData("varchar(30)")]
    [InlineData("nvarchar(20)")]
    [InlineData("char(20)")]
    [InlineData("nchar(20)")]
    [InlineData("nvarchar(100)")]
    public void A_string_key_that_fits_the_column_has_no_error(string columnType)
    {
        NoErrors(Run($"CREATE TABLE Territories (TerritoryCode {columnType} PRIMARY KEY, Name nvarchar(40))",
            Keyed("Territory", "Territories", "TerritoryCode", KeyType.String, max: 20)));
    }

    [SqlServerFact]
    public void A_string_key_on_a_uniqueidentifier_or_integer_column_is_an_error()
    {
        var onUuid = Run("CREATE TABLE Territories (TerritoryCode uniqueidentifier PRIMARY KEY, Name nvarchar(40))", Keyed("Territory", "Territories", "TerritoryCode", KeyType.String, max: 20));
        Assert.Equal("Sales.Territory: a string key needs a text column but column TerritoryCode of Territories is uuid", Error(onUuid, "TerritoryCode").Message);
        var onInt = Run("CREATE TABLE Territories (TerritoryCode int PRIMARY KEY, Name nvarchar(40))", Keyed("Territory", "Territories", "TerritoryCode", KeyType.String, max: 20));
        Assert.Equal("Sales.Territory: a string key needs a text column but column TerritoryCode of Territories is integer", Error(onInt, "TerritoryCode").Message);
    }

    // ---- integer keys are unchanged ------------------------------------------------------------------------------------

    [SqlServerFact]
    public void An_integer_key_keeps_its_check_and_message()
    {
        var entity = Keyed("Category", "Categories", "CategoryId", KeyType.Int);
        NoErrors(Run("CREATE TABLE Categories (CategoryId int IDENTITY(1,1) PRIMARY KEY, Name nvarchar(40))", entity));
        var findings = Run("CREATE TABLE Categories (CategoryId nvarchar(20) PRIMARY KEY, Name nvarchar(40))", entity);
        Assert.Equal("Sales.Category: the column CategoryId of Categories is text and field id is id", Error(findings, "CategoryId").Message);
    }

    // ---- reference columns ---------------------------------------------------------------------------------------------

    private const string Territories = "CREATE TABLE Territories (TerritoryCode nvarchar(20) PRIMARY KEY, Name nvarchar(40));\n";
    private static EntityDef Territory() => Keyed("Territory", "Territories", "TerritoryCode", KeyType.String, max: 20);

    [SqlServerFact]
    public void A_reference_to_a_string_key_on_an_integer_column_is_an_error_naming_the_reference_and_the_key_type()
    {
        var findings = Run(Territories + "CREATE TABLE Orders (OrderID int PRIMARY KEY, TerritoryCode int)", Territory(), Order(KeyType.String));
        var error = Error(findings, "TerritoryCode");
        Assert.Equal(("Sales.Order", "Orders"), (error.Entity, error.Table));
        Assert.Equal("Sales.Order: reference territory targets a string key and needs a text column but column TerritoryCode of Orders is integer", error.Message);
    }

    [SqlServerFact]
    public void A_reference_to_a_string_key_on_a_text_column_has_no_error()
    {
        NoErrors(Run(Territories + "CREATE TABLE Orders (OrderID int PRIMARY KEY, TerritoryCode nvarchar(20) REFERENCES Territories)", Territory(), Order(KeyType.String)));
    }

    [SqlServerFact]
    public void A_reference_to_a_uuid_key_needs_a_uniqueidentifier_column()
    {
        var shipper = Keyed("Territory", "Territories", "TerritoryCode", KeyType.Uuid);
        var onText = Run("CREATE TABLE Territories (TerritoryCode uniqueidentifier PRIMARY KEY, Name nvarchar(40));\nCREATE TABLE Orders (OrderID int PRIMARY KEY, TerritoryCode nvarchar(36))",
            shipper, Order(KeyType.Uuid));
        Assert.Equal("Sales.Order: reference territory targets a uuid key and needs a uniqueidentifier column but column TerritoryCode of Orders is text", Error(onText, "TerritoryCode").Message);
        NoErrors(Run("CREATE TABLE Territories (TerritoryCode uniqueidentifier PRIMARY KEY, Name nvarchar(40));\nCREATE TABLE Orders (OrderID int PRIMARY KEY, TerritoryCode uniqueidentifier)",
            shipper, Order(KeyType.Uuid)));
    }

    [SqlServerFact]
    public void A_reference_to_an_integer_key_is_unchanged()
    {
        var category = Keyed("Territory", "Territories", "TerritoryCode", KeyType.Int);
        NoErrors(Run("CREATE TABLE Territories (TerritoryCode int PRIMARY KEY, Name nvarchar(40));\nCREATE TABLE Orders (OrderID int PRIMARY KEY, TerritoryCode int)",
            category, Order(KeyType.Int)));
        var findings = Run("CREATE TABLE Territories (TerritoryCode int PRIMARY KEY, Name nvarchar(40));\nCREATE TABLE Orders (OrderID int PRIMARY KEY, TerritoryCode nvarchar(20))",
            category, Order(KeyType.Int));
        Assert.Equal("Sales.Order: the column TerritoryCode of Orders is text and field territory is ref", Error(findings, "TerritoryCode").Message);
    }
}
