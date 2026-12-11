using Karu.Data.Migrations;
using Karu.Metamodel;
using static Karu.Data.PostgreSql.Tests.TestSupport;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>add-composite-keys, task 1.5 (storage-mapping "Composite key columns of a mapped entity"): the mapped schema
/// check compares every key column, in key order, with the table's primary key or a unique index, on PostgreSQL. Tables are created
/// in a <see cref="PgSchema"/> by each test.</summary>
public class CompositeMappedKeyCheckTests
{
    private const string Dialect = "postgresql";

    private static EntityDef OrderLine()
    {
        var storage = new EntityStorage(StorageMode.Mapped, null, KeyGeneration.None, null, SoftDeleteDef.None, DeleteMode.Hard, false, [], null);
        var order = new FieldDef("order", FieldType.Ref, "OrderID", new Label("order", "Order"), required: true,
            target: new ReferenceTarget("Sales.Order", "Orders", null, "OrderID", Mapped: true), mapped: true);
        var product = new FieldDef("product", FieldType.Int, "ProductID", new Label("product", "Product"), required: true, mapped: true);
        var quantity = new FieldDef("quantity", FieldType.Int, "Quantity", new Label("quantity", "Quantity"), required: true, mapped: true);
        return new("sales", "OrderLine", [order, product, quantity], storage: storage, table: "OrderDetails", key: KeyDef.Composite([order, product]));
    }

    private static List<MappedSchemaFinding> Run(string sql)
    {
        using var schema = new PgSchema();
        using var c = schema.Open();
        Exec(c, sql);
        var model = new AppModel("shop", "Shop", [new FeatureDef("sales", "Sales", [OrderLine()])], [new DataSourceDef("default", Dialect, null)]);
        return [.. MappedSchemaCheck.Check(model, schema.Provider, c, Dialect)];
    }

    private static string Table(string key) =>
        "CREATE TABLE \"OrderDetails\" (\"OrderID\" integer NOT NULL, \"ProductID\" integer NOT NULL, \"Quantity\" integer NOT NULL" + key + ")";

    private static IEnumerable<MappedSchemaFinding> Errors(IEnumerable<MappedSchemaFinding> findings) =>
        findings.Where(f => f.Severity == MappedSchemaSeverity.Error);

    [PostgresFact]
    public void A_composite_key_matching_the_primary_key_in_order_has_no_error()
    {
        Assert.Empty(Errors(Run(Table(", PRIMARY KEY (\"OrderID\", \"ProductID\")"))));
    }

    [PostgresFact]
    public void A_primary_key_in_the_wrong_column_order_is_an_error_naming_the_entity()
    {
        var error = Assert.Single(Errors(Run(Table(", PRIMARY KEY (\"ProductID\", \"OrderID\")"))));
        Assert.Equal(("Sales.OrderLine", "OrderDetails"), (error.Entity, error.Table));
        Assert.Equal("Sales.OrderLine: the key order (OrderID, ProductID) does not match the order of the table's key of OrderDetails; the primary key is (ProductID, OrderID)", error.Message);
    }

    [PostgresFact]
    public void A_unique_index_covering_the_same_columns_in_order_has_no_error()
    {
        var findings = Run(Table("") + "; CREATE UNIQUE INDEX \"UX_OrderDetails\" ON \"OrderDetails\" (\"OrderID\", \"ProductID\")");
        Assert.Empty(Errors(findings));
        Assert.Contains(findings, f => f.Severity == MappedSchemaSeverity.Warning && f.Message.Contains("has no primary key"));
    }

    [PostgresFact]
    public void A_unique_index_in_the_wrong_order_is_an_error()
    {
        var findings = Run(Table("") + "; CREATE UNIQUE INDEX \"UX_OrderDetails\" ON \"OrderDetails\" (\"ProductID\", \"OrderID\")");
        Assert.Contains("does not match the order", Assert.Single(Errors(findings)).Message);
    }

    [PostgresFact]
    public void A_primary_key_of_only_one_key_column_is_an_error()
    {
        var error = Assert.Single(Errors(Run(Table(", PRIMARY KEY (\"OrderID\")"))));
        Assert.Equal("Sales.OrderLine: key columns (OrderID, ProductID) of OrderDetails do not identify one row; they are neither the primary key nor covered by a unique index in that order; the primary key is (OrderID)", error.Message);
    }
}
