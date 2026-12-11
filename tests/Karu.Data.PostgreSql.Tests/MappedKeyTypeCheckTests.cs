using Karu.Data.Migrations;
using Karu.Metamodel;
using static Karu.Data.PostgreSql.Tests.TestSupport;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>add-record-keys, task 5.4 (mapped-schema-check "Key column types"): the check compares a mapped key column and
/// the reference columns with the key type, on PostgreSQL. Tables are created in a <see cref="PgSchema"/> by each test.</summary>
public class MappedKeyTypeCheckTests
{
    private const string Dialect = "postgresql";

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
        using var schema = new PgSchema();
        using var c = schema.Open();
        Exec(c, sql);
        var model = new AppModel("shop", "Shop", [new FeatureDef("sales", "Sales", entities)], [new DataSourceDef("default", Dialect, null)]);
        return [.. MappedSchemaCheck.Check(model, schema.Provider, c, Dialect)];
    }

    private static MappedSchemaFinding Error(IEnumerable<MappedSchemaFinding> findings, string column) =>
        Assert.Single(findings, f => f.Severity == MappedSchemaSeverity.Error && f.Column == column);

    private static void NoErrors(IEnumerable<MappedSchemaFinding> findings) => Assert.DoesNotContain(findings, f => f.Severity == MappedSchemaSeverity.Error);

    // ---- uuid keys ---------------------------------------------------------------------------------------------------

    [PostgresFact]
    public void A_uuid_key_on_a_text_column_is_an_error_saying_it_needs_a_uuid_column()
    {
        var findings = Run("CREATE TABLE \"Shippers\" (\"ShipperId\" text PRIMARY KEY, \"Name\" text)", Keyed("Shipper", "Shippers", "ShipperId", KeyType.Uuid));
        var error = Error(findings, "ShipperId");
        Assert.Equal(("Sales.Shipper", "Shippers"), (error.Entity, error.Table));
        Assert.Equal("Sales.Shipper: a uuid key needs a uuid column but column ShipperId of Shippers is text", error.Message);
    }

    [PostgresFact]
    public void A_uuid_key_on_a_uuid_column_has_no_error()
    {
        NoErrors(Run("CREATE TABLE \"Shippers\" (\"ShipperId\" uuid PRIMARY KEY, \"Name\" text)", Keyed("Shipper", "Shippers", "ShipperId", KeyType.Uuid)));
    }

    [PostgresFact]
    public void A_uuid_key_on_an_integer_column_is_an_error()
    {
        var findings = Run("CREATE TABLE \"Shippers\" (\"ShipperId\" bigint PRIMARY KEY, \"Name\" text)", Keyed("Shipper", "Shippers", "ShipperId", KeyType.Uuid));
        Assert.Equal("Sales.Shipper: a uuid key needs a uuid column but column ShipperId of Shippers is integer", Error(findings, "ShipperId").Message);
    }

    // ---- string keys -------------------------------------------------------------------------------------------------

    [PostgresFact]
    public void A_string_key_longer_than_the_column_is_an_error_naming_both_lengths()
    {
        var findings = Run("CREATE TABLE \"Territories\" (\"TerritoryCode\" varchar(10) PRIMARY KEY, \"Name\" text)",
            Keyed("Territory", "Territories", "TerritoryCode", KeyType.String, max: 20));
        Assert.Equal("Sales.Territory: key column TerritoryCode of Territories holds at most 10 characters but the key allows 20", Error(findings, "TerritoryCode").Message);
    }

    [PostgresTheory]
    [InlineData("varchar(20)")]
    [InlineData("varchar(30)")]
    [InlineData("char(20)")]
    [InlineData("text")]
    public void A_string_key_that_fits_the_column_has_no_error(string columnType)
    {
        NoErrors(Run($"CREATE TABLE \"Territories\" (\"TerritoryCode\" {columnType} PRIMARY KEY, \"Name\" text)",
            Keyed("Territory", "Territories", "TerritoryCode", KeyType.String, max: 20)));
    }

    [PostgresFact]
    public void A_string_key_on_a_uuid_or_integer_column_is_an_error()
    {
        var onUuid = Run("CREATE TABLE \"Territories\" (\"TerritoryCode\" uuid PRIMARY KEY, \"Name\" text)", Keyed("Territory", "Territories", "TerritoryCode", KeyType.String, max: 20));
        Assert.Equal("Sales.Territory: a string key needs a text column but column TerritoryCode of Territories is uuid", Error(onUuid, "TerritoryCode").Message);
        var onInt = Run("CREATE TABLE \"Territories\" (\"TerritoryCode\" integer PRIMARY KEY, \"Name\" text)", Keyed("Territory", "Territories", "TerritoryCode", KeyType.String, max: 20));
        Assert.Equal("Sales.Territory: a string key needs a text column but column TerritoryCode of Territories is integer", Error(onInt, "TerritoryCode").Message);
    }

    // ---- integer keys are unchanged ------------------------------------------------------------------------------------

    [PostgresFact]
    public void An_integer_key_keeps_its_check_and_message()
    {
        var entity = Keyed("Category", "Categories", "CategoryId", KeyType.Int);
        NoErrors(Run("CREATE TABLE \"Categories\" (\"CategoryId\" integer GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, \"Name\" text)", entity));
        var findings = Run("CREATE TABLE \"Categories\" (\"CategoryId\" text PRIMARY KEY, \"Name\" text)", entity);
        Assert.Equal("Sales.Category: the column CategoryId of Categories is text and field id is id", Error(findings, "CategoryId").Message);
    }

    // ---- reference columns ---------------------------------------------------------------------------------------------

    private const string Territories = "CREATE TABLE \"Territories\" (\"TerritoryCode\" varchar(20) PRIMARY KEY, \"Name\" text);\n";
    private static EntityDef Territory() => Keyed("Territory", "Territories", "TerritoryCode", KeyType.String, max: 20);

    [PostgresFact]
    public void A_reference_to_a_string_key_on_an_integer_column_is_an_error_naming_the_reference_and_the_key_type()
    {
        var findings = Run(Territories + "CREATE TABLE \"Orders\" (\"OrderID\" integer PRIMARY KEY, \"TerritoryCode\" integer)", Territory(), Order(KeyType.String));
        var error = Error(findings, "TerritoryCode");
        Assert.Equal(("Sales.Order", "Orders"), (error.Entity, error.Table));
        Assert.Equal("Sales.Order: reference territory targets a string key and needs a text column but column TerritoryCode of Orders is integer", error.Message);
    }

    [PostgresFact]
    public void A_reference_to_a_string_key_on_a_text_column_has_no_error()
    {
        NoErrors(Run(Territories + "CREATE TABLE \"Orders\" (\"OrderID\" integer PRIMARY KEY, \"TerritoryCode\" varchar(20) REFERENCES \"Territories\")",
            Territory(), Order(KeyType.String)));
    }

    [PostgresFact]
    public void A_reference_to_a_uuid_key_needs_a_uuid_column()
    {
        var shipper = Keyed("Territory", "Territories", "TerritoryCode", KeyType.Uuid);
        var onText = Run("CREATE TABLE \"Territories\" (\"TerritoryCode\" uuid PRIMARY KEY, \"Name\" text);\nCREATE TABLE \"Orders\" (\"OrderID\" integer PRIMARY KEY, \"TerritoryCode\" text)",
            shipper, Order(KeyType.Uuid));
        Assert.Equal("Sales.Order: reference territory targets a uuid key and needs a uuid column but column TerritoryCode of Orders is text", Error(onText, "TerritoryCode").Message);
        NoErrors(Run("CREATE TABLE \"Territories\" (\"TerritoryCode\" uuid PRIMARY KEY, \"Name\" text);\nCREATE TABLE \"Orders\" (\"OrderID\" integer PRIMARY KEY, \"TerritoryCode\" uuid)",
            shipper, Order(KeyType.Uuid)));
    }

    [PostgresFact]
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
