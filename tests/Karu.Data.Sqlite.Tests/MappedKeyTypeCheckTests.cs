using Karu.Data.Migrations;
using Karu.Metamodel;
using static Karu.Data.Sqlite.Tests.TestSupport;

namespace Karu.Data.Sqlite.Tests;

/// <summary>add-record-keys, task 5.4 (mapped-schema-check "Key column types"): the check compares a mapped key column and
/// the reference columns with the key type, on SQLite (a uuid key is a text column there). Tables are created in a temp database by each test.</summary>
public class MappedKeyTypeCheckTests
{
    private const string Dialect = "sqlite";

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
        using var db = new TempDb();
        using var c = db.Open();
        Exec(c, sql);
        var model = new AppModel("shop", "Shop", [new FeatureDef("sales", "Sales", entities)], [new DataSourceDef("default", Dialect, null)]);
        return [.. MappedSchemaCheck.Check(model, db.Provider, c, Dialect)];
    }

    private static MappedSchemaFinding Error(IEnumerable<MappedSchemaFinding> findings, string column) =>
        Assert.Single(findings, f => f.Severity == MappedSchemaSeverity.Error && f.Column == column);

    private static void NoErrors(IEnumerable<MappedSchemaFinding> findings) => Assert.DoesNotContain(findings, f => f.Severity == MappedSchemaSeverity.Error);

    // ---- uuid keys ---------------------------------------------------------------------------------------------------

    [Fact]
    public void A_uuid_key_on_a_text_column_has_no_error_on_sqlite()
    {
        NoErrors(Run("CREATE TABLE \"Shippers\" (\"ShipperId\" text PRIMARY KEY, \"Name\" text)", Keyed("Shipper", "Shippers", "ShipperId", KeyType.Uuid)));
    }

    [Fact]
    public void A_uuid_key_on_a_char_36_column_has_no_error()
    {
        NoErrors(Run("CREATE TABLE \"Shippers\" (\"ShipperId\" char(36) PRIMARY KEY, \"Name\" text)", Keyed("Shipper", "Shippers", "ShipperId", KeyType.Uuid)));
    }

    [Fact]
    public void A_uuid_key_on_an_integer_column_is_an_error()
    {
        var findings = Run("CREATE TABLE \"Shippers\" (\"ShipperId\" integer PRIMARY KEY, \"Name\" text)", Keyed("Shipper", "Shippers", "ShipperId", KeyType.Uuid));
        var error = Error(findings, "ShipperId");
        Assert.Equal(("Sales.Shipper", "Shippers"), (error.Entity, error.Table));
        Assert.Equal("Sales.Shipper: a uuid key needs a text column but column ShipperId of Shippers is integer", error.Message);
    }

    // ---- string keys -------------------------------------------------------------------------------------------------

    [Fact]
    public void A_string_key_longer_than_the_column_is_an_error_naming_both_lengths()
    {
        var findings = Run("CREATE TABLE \"Territories\" (\"TerritoryCode\" varchar(10) PRIMARY KEY, \"Name\" text)",
            Keyed("Territory", "Territories", "TerritoryCode", KeyType.String, max: 20));
        Assert.Equal("Sales.Territory: key column TerritoryCode of Territories holds at most 10 characters but the key allows 20", Error(findings, "TerritoryCode").Message);
    }

    [Theory]
    [InlineData("varchar(20)")]
    [InlineData("varchar(30)")]
    [InlineData("char(20)")]
    [InlineData("text")]
    public void A_string_key_that_fits_the_column_has_no_error(string columnType)
    {
        NoErrors(Run($"CREATE TABLE \"Territories\" (\"TerritoryCode\" {columnType} PRIMARY KEY, \"Name\" text)",
            Keyed("Territory", "Territories", "TerritoryCode", KeyType.String, max: 20)));
    }

    [Fact]
    public void A_string_key_on_an_integer_column_is_an_error()
    {
        var onInt = Run("CREATE TABLE \"Territories\" (\"TerritoryCode\" integer PRIMARY KEY, \"Name\" text)", Keyed("Territory", "Territories", "TerritoryCode", KeyType.String, max: 20));
        Assert.Equal("Sales.Territory: a string key needs a text column but column TerritoryCode of Territories is integer", Error(onInt, "TerritoryCode").Message);
    }

    // ---- integer keys are unchanged ------------------------------------------------------------------------------------

    [Fact]
    public void An_integer_key_keeps_its_check_and_message()
    {
        var entity = Keyed("Category", "Categories", "CategoryId", KeyType.Int);
        NoErrors(Run("CREATE TABLE \"Categories\" (\"CategoryId\" integer PRIMARY KEY, \"Name\" text)", entity));
        var findings = Run("CREATE TABLE \"Categories\" (\"CategoryId\" text PRIMARY KEY, \"Name\" text)", entity);
        Assert.Equal("Sales.Category: the column CategoryId of Categories is text and field id is id", Error(findings, "CategoryId").Message);
    }

    // ---- reference columns ---------------------------------------------------------------------------------------------

    private const string Territories = "CREATE TABLE \"Territories\" (\"TerritoryCode\" varchar(20) PRIMARY KEY, \"Name\" text);\n";
    private static EntityDef Territory() => Keyed("Territory", "Territories", "TerritoryCode", KeyType.String, max: 20);

    [Fact]
    public void A_reference_to_a_string_key_on_an_integer_column_is_an_error_naming_the_reference_and_the_key_type()
    {
        var findings = Run(Territories + "CREATE TABLE \"Orders\" (\"OrderID\" integer PRIMARY KEY, \"TerritoryCode\" integer)", Territory(), Order(KeyType.String));
        var error = Error(findings, "TerritoryCode");
        Assert.Equal(("Sales.Order", "Orders"), (error.Entity, error.Table));
        Assert.Equal("Sales.Order: reference territory targets a string key and needs a text column but column TerritoryCode of Orders is integer", error.Message);
    }

    [Fact]
    public void A_reference_to_a_string_key_on_a_text_column_has_no_error()
    {
        NoErrors(Run(Territories + "CREATE TABLE \"Orders\" (\"OrderID\" integer PRIMARY KEY, \"TerritoryCode\" varchar(20) REFERENCES \"Territories\")",
            Territory(), Order(KeyType.String)));
    }

    [Fact]
    public void A_reference_to_a_uuid_key_needs_a_text_column()
    {
        var shipper = Keyed("Territory", "Territories", "TerritoryCode", KeyType.Uuid);
        var onInt = Run("CREATE TABLE \"Territories\" (\"TerritoryCode\" text PRIMARY KEY, \"Name\" text);\nCREATE TABLE \"Orders\" (\"OrderID\" integer PRIMARY KEY, \"TerritoryCode\" integer)",
            shipper, Order(KeyType.Uuid));
        Assert.Equal("Sales.Order: reference territory targets a uuid key and needs a text column but column TerritoryCode of Orders is integer", Error(onInt, "TerritoryCode").Message);
        NoErrors(Run("CREATE TABLE \"Territories\" (\"TerritoryCode\" text PRIMARY KEY, \"Name\" text);\nCREATE TABLE \"Orders\" (\"OrderID\" integer PRIMARY KEY, \"TerritoryCode\" text)",
            shipper, Order(KeyType.Uuid)));
    }

    [Fact]
    public void A_reference_to_an_integer_key_is_unchanged()
    {
        var category = Keyed("Territory", "Territories", "TerritoryCode", KeyType.Int);
        NoErrors(Run("CREATE TABLE \"Territories\" (\"TerritoryCode\" integer PRIMARY KEY, \"Name\" text);\nCREATE TABLE \"Orders\" (\"OrderID\" integer PRIMARY KEY, \"TerritoryCode\" integer)",
            category, Order(KeyType.Int)));
        var findings = Run("CREATE TABLE \"Territories\" (\"TerritoryCode\" integer PRIMARY KEY, \"Name\" text);\nCREATE TABLE \"Orders\" (\"OrderID\" integer PRIMARY KEY, \"TerritoryCode\" text)",
            category, Order(KeyType.Int));
        Assert.Equal("Sales.Order: the column TerritoryCode of Orders is text and field territory is ref", Error(findings, "TerritoryCode").Message);
    }
}
