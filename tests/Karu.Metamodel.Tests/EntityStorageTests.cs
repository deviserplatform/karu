using Karu.Metamodel;

namespace Karu.Metamodel.Tests;

/// <summary>Storage types of add-storage-mapping (design D5): defaults, mapped names, integer widths and the mapped entity.</summary>
public class EntityStorageTests
{
    static FieldDef Text(string name, string column, bool mapped = true, string? type = null) =>
        new(name, FieldType.String, column, new Label(name, name), mapped: mapped, physicalType: type);

    static EntityDef Mapped(EntityStorage storage, params FieldDef[] fields) =>
        new("sales", "Order", fields, storage: storage, table: "Orders", id: FieldDef.ForMappedId("OrderID", "integer"));

    static EntityStorage Storage(SoftDeleteDef? soft = null, DeleteMode delete = DeleteMode.Disabled, bool readOnly = false, string? schema = null) =>
        new(StorageMode.Mapped, schema, KeyGeneration.Identity, null, soft ?? SoftDeleteDef.None, delete, readOnly, [], null);

    [Fact]
    public void Default_storage_is_managed()
    {
        var s = EntityStorage.Managed;
        Assert.Equal((StorageMode.Managed, false, KeyGeneration.Identity, DeleteMode.Soft, false),
            (s.Mode, s.IsMapped, s.KeyGeneration, s.DeleteMode, s.ReadOnly));
        Assert.Equal(SoftDeleteKind.Platform, s.SoftDelete.Kind);
        Assert.Equal("deleted_at", s.SoftDelete.Column);
        Assert.Null(s.Schema);
        Assert.Empty(s.Ignore);

        var product = new EntityDef("catalogue", "Product", []);
        Assert.Same(EntityStorage.Managed, product.Storage);
        Assert.False(product.IsMapped);
        Assert.True(product.HasDeletedAt);
        Assert.Equal("deleted_at", product.DeletedAt.Column);
        Assert.Equal(["id", "deletedAt"], product.Fields.Select(f => f.Name));
        Assert.Equal("catalogue_product", product.Table);
    }

    [Theory]
    [InlineData("smallint", 16)]
    [InlineData("int2", 16)]
    [InlineData("integer", 32)]
    [InlineData("int4", 32)]
    [InlineData("INT", 32)]
    [InlineData("bigint", 64)]
    [InlineData("numeric", 64)]
    [InlineData(null, 64)]
    public void Integer_width_follows_the_declared_type(string? type, int width) =>
        Assert.Equal(width, Text("n", "n", type: type).IntegerWidth);

    [Fact]
    public void Mapped_field_names_keep_their_case_and_managed_ones_do_not()
    {
        var field = Text("shipCity", "ShipCity");
        Assert.Equal("ShipCity", field.Column);
        Assert.Throws<ArgumentException>(() => Text("shipCity", "ShipCity", mapped: false));
        Assert.Throws<ArgumentException>(() => Text("x", "KARU_x"));
        Assert.Throws<ArgumentException>(() => Text("x", "a.b"));
    }

    [Fact]
    public void Part_columns_need_a_common_prefix_for_managed_fields_only()
    {
        var parts = new[] { Text("city", "City"), Text("country", "Country") };
        var managedParts = new[] { Text("city", "ship_city", false) };
        Assert.Throws<ArgumentException>(() => new FieldDef("ship", FieldType.Value, "ship", new Label("ship", "Ship"),
            valueObject: "Sales.Place", parts: parts));
        _ = new FieldDef("ship", FieldType.Value, "ship", new Label("ship", "Ship"), valueObject: "Sales.Place", parts: managedParts);
        var mapped = new FieldDef("ship", FieldType.Value, "ship", new Label("ship", "Ship"), valueObject: "Sales.Place", parts: parts, mapped: true);
        Assert.Equal(["City", "Country"], mapped.Parts.Select(p => p.Column));
    }

    [Fact]
    public void Value_field_of_a_mapped_entity_uses_the_given_part_columns()
    {
        var place = new ValueObjectDef("sales", "Place", [new FieldDef("city", FieldType.String, "city", new Label("c", "City"))]);
        var field = FieldDef.ForValue("place", new Label("place", "Place"), place,
            partColumns: new Dictionary<string, (string Column, string? Type)> { ["city"] = ("City", "varchar") });
        var part = Assert.Single(field.Parts);
        Assert.Equal(("City", "varchar"), (part.Column, part.PhysicalType));
        Assert.Equal("place_city", FieldDef.ForValue("place", new Label("place", "Place"), place).Parts[0].Column);
    }

    [Fact]
    public void Reference_target_defaults_and_mapped_names()
    {
        var plain = new ReferenceTarget("Sales.Customer", "sales_customer");
        Assert.Equal((null, "id", false), (plain.Schema, plain.KeyColumn, plain.Mapped));
        var mapped = new ReferenceTarget("Sales.Customer", "Customers", "sales", "CustomerID", true);
        var field = new FieldDef("customer", FieldType.Ref, "CustomerID", new Label("c", "Customer"), target: mapped, mapped: true);
        Assert.Equal(("sales", "Customers", "CustomerID"), (field.Target!.Schema, field.Target.Table, field.Target.KeyColumn));
        // A managed field may reference a mapped target and keeps its own derived column.
        _ = new FieldDef("customer", FieldType.Ref, "customer_id", new Label("c", "Customer"), target: mapped);
        Assert.Throws<ArgumentException>(() => new FieldDef("customer", FieldType.Ref, "customer_id", new Label("c", "Customer"),
            target: new ReferenceTarget("Sales.Customer", "Customers")));
    }

    [Fact]
    public void Mapped_entity_has_its_own_id_and_no_deleted_at()
    {
        var order = Mapped(Storage(new SoftDeleteDef(SoftDeleteKind.Timestamp, "CancelledAt")), Text("number", "OrderNumber"));
        Assert.True(order.IsMapped);
        Assert.False(order.HasDeletedAt);
        Assert.Equal("Orders", order.Table);
        Assert.Equal(["id", "number"], order.Fields.Select(f => f.Name));
        Assert.Equal(("OrderID", FieldType.Id, "integer", 32), (order.Id.Column, order.Id.Type, order.Id.PhysicalType, order.Id.IntegerWidth));
        Assert.True(order.Id.IsPlatform);
        Assert.Equal(["OrderID", "OrderNumber"], order.Columns.Select(c => c.Column));
        var ex = Assert.Throws<InvalidOperationException>(() => order.DeletedAt);
        Assert.Contains("Sales.Order", ex.Message);
        Assert.Equal(SoftDeleteKind.Timestamp, order.SoftDelete.Kind);
        Assert.Equal("CancelledAt", order.SoftDelete.Column);
        Assert.Equal("EntityDef Sales.Order", order.ToString());
    }

    [Fact]
    public void Mapped_entity_needs_table_and_id_and_managed_entities_refuse_them()
    {
        Assert.Throws<ArgumentException>(() => new EntityDef("sales", "Order", [], storage: Storage()));
        Assert.Throws<ArgumentException>(() => new EntityDef("sales", "Order", [], storage: Storage(), table: "Orders"));
        Assert.Throws<ArgumentException>(() => new EntityDef("sales", "Order", [], storage: Storage(), table: "karu_orders", id: FieldDef.ForMappedId("id")));
        Assert.Throws<ArgumentException>(() => new EntityDef("sales", "Order", [], storage: Storage(schema: "a.b"), table: "Orders", id: FieldDef.ForMappedId("id")));
        Assert.Throws<ArgumentException>(() => new EntityDef("sales", "Order", [], table: "Orders"));
    }

    [Fact]
    public void Mapped_child_has_the_owner_column_after_the_id()
    {
        var root = new ReferenceTarget("Sales.Order", "Orders", null, "OrderID", true);
        var owner = FieldDef.ForOwner("sales", "OrderItem", "Order", root, column: "order_id", physicalType: "integer");
        var child = new EntityDef("sales", "OrderItem", [Text("note", "note")], owner: new OwnerDef("Sales.Order", "items"), ownerField: owner,
            storage: Storage(), table: "order_items", id: FieldDef.ForMappedId("order_item_id"));
        Assert.Equal(["id", "order", "note"], child.Fields.Select(f => f.Name));
        Assert.Equal(["order_item_id", "order_id", "note"], child.Columns.Select(c => c.Column));
    }

    [Theory]
    [InlineData(false, DeleteMode.Soft, true, true, true)]
    [InlineData(false, DeleteMode.Hard, true, true, true)]
    [InlineData(false, DeleteMode.Disabled, true, true, false)]
    [InlineData(true, DeleteMode.Hard, false, false, false)]
    [InlineData(true, DeleteMode.Disabled, false, false, false)]
    public void Allows_follows_the_storage_flags(bool readOnly, DeleteMode delete, bool create, bool update, bool remove)
    {
        var entity = Mapped(Storage(delete: delete, readOnly: readOnly));
        Assert.True(entity.Allows(StandardAction.Read));
        Assert.Equal(create, entity.Allows(StandardAction.Create));
        Assert.Equal(update, entity.Allows(StandardAction.Update));
        Assert.Equal(remove, entity.Allows(StandardAction.Delete));
        Assert.Equal(remove, entity.DeleteAllowed);
        Assert.Equal(readOnly, entity.ReadOnly);
    }

    [Fact]
    public void Managed_entity_allows_everything()
    {
        var product = new EntityDef("catalogue", "Product", []);
        foreach (var action in Enum.GetValues<StandardAction>()) Assert.True(product.Allows(action));
    }

    [Fact]
    public void Schema_and_soft_delete_kinds()
    {
        var order = Mapped(Storage(new SoftDeleteDef(SoftDeleteKind.Flag, "is_deleted", "boolean"), DeleteMode.Soft, schema: "sales"));
        Assert.Equal("sales", order.Schema);
        Assert.Equal(("is_deleted", "boolean", true), (order.SoftDelete.Column, order.SoftDelete.PhysicalType, order.SoftDelete.IsSoft));
        Assert.False(SoftDeleteDef.None.IsSoft);
    }
}
