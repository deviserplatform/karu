using Karu.Metamodel;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>A code-built mapped model for the group 5 read tests: legacy-shaped names, three live conditions, a schema,
/// a mapped join target and a read-only view. Named for its group so it cannot collide with another group's helper.</summary>
internal static class MappedReadModelG5
{
    private static EntityStorage Storage(SoftDeleteDef soft, string? schema = null, bool readOnly = false) =>
        new(StorageMode.Mapped, schema, KeyGeneration.Identity, null, soft, soft.IsSoft ? DeleteMode.Soft : DeleteMode.Hard,
            readOnly, [], null);

    private static FieldDef F(string entity, string name, FieldType type, string column, bool required = false,
        string? physicalType = null, ReferenceTarget? target = null) =>
        new(name, type, column, Label.ForField("sales", entity, name), required: required, precision: 12, scale: 2,
            target: target, physicalType: physicalType, mapped: true);

    private static ReferenceTarget Target(string name, string table, string key, string? schema = null) =>
        new("Sales." + name, table, schema, key, Mapped: true);

    public static EntityDef Category { get; } = new("sales", "Category", [F("Category", "name", FieldType.String, "name", true)],
        storage: Storage(SoftDeleteDef.None), table: "categories", id: FieldDef.ForMappedId("category_id", "smallint"));

    public static EntityDef Customer { get; } = new("sales", "Customer",
        [F("Customer", "companyName", FieldType.String, "CompanyName", true)],
        storage: Storage(SoftDeleteDef.None), table: "Customers", id: FieldDef.ForMappedId("CustomerID"));

    public static EntityDef Product { get; } = new("sales", "Product",
        [
            F("Product", "name", FieldType.String, "product_name", true),
            F("Product", "category", FieldType.Ref, "category_id", physicalType: "smallint", target: Target("Category", "categories", "category_id")),
            F("Product", "unitPrice", FieldType.Decimal, "unit_price"),
        ],
        storage: Storage(new SoftDeleteDef(SoftDeleteKind.Flag, "is_deleted")), table: "products", id: FieldDef.ForMappedId("product_id"));

    public static EntityDef Order { get; } = new("sales", "Order",
        [
            F("Order", "customer", FieldType.Ref, "CustomerID", target: Target("Customer", "Customers", "CustomerID")),
            F("Order", "orderDate", FieldType.DateTime, "OrderDate"),
            F("Order", "shipCity", FieldType.String, "ShipCity"),
        ],
        storage: Storage(new SoftDeleteDef(SoftDeleteKind.Timestamp, "CancelledAt", "timestamp")), table: "Orders", id: FieldDef.ForMappedId("OrderID"));

    /// <summary>In schema <c>stock</c> (PostgreSQL only at run time) with a flag, referencing a table in the same schema.</summary>
    public static EntityDef Item { get; } = new("sales", "Item",
        [
            F("Item", "label", FieldType.String, "label", true),
            F("Item", "slot", FieldType.Ref, "slot_id", target: Target("Slot", "slots", "slot_id", "stock")),
        ],
        storage: Storage(new SoftDeleteDef(SoftDeleteKind.Flag, "removed"), "stock"), table: "items", id: FieldDef.ForMappedId("item_id"));

    public static EntityDef Slot { get; } = new("sales", "Slot", [F("Slot", "code", FieldType.String, "code", true)],
        storage: Storage(SoftDeleteDef.None, "stock"), table: "slots", id: FieldDef.ForMappedId("slot_id"));

    public static EntityDef ProductSales { get; } = new("sales", "ProductSales",
        [
            F("ProductSales", "productName", FieldType.String, "product_name"),
            F("ProductSales", "totalSold", FieldType.Int, "total_sold"),
        ],
        storage: Storage(SoftDeleteDef.None, readOnly: true), table: "product_sales", id: FieldDef.ForMappedId("product_id"));

    public static AppModel Model(string dialect = "sqlite")
    {
        QueryDef[] queries =
        [
            new("OrdersByCustomer", "sales", "Sales.Order", ["customer.companyName", "orderDate", "shipCity"],
                new CondCompare("shipCity", CondOp.StartsWith, "Ber"), [new OrderDef("customer.companyName")]),
        ];
        return new AppModel("legacy", "Legacy",
            [new FeatureDef("sales", "Sales", [Category, Customer, Product, Order, Item, Slot, ProductSales], queries)],
            new DataSourceDef("default", dialect, null));
    }
}
