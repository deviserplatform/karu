using Karu.Metamodel;

namespace Karu.Metamodel.Tests;

/// <summary>Aggregate roots, child collections and owner fields in the metamodel (add-children-and-value-objects
/// design D3).</summary>
public class AggregateMetamodelTests
{
    static FieldDef Str(string entity, string name, bool required = false) =>
        new(name, FieldType.String, Naming.Column(name), Label.ForField("customers", entity, name), required: required);

    static readonly ReferenceTarget CustomerTarget = new("Customers.Customer", "customers_customer");

    static ChildCollectionDef Addresses(ConditionDef? readonlyWhen = null) =>
        new("addresses", "Customers.CustomerAddress", Label.ForField("customers", "Customer", "addresses"), readonlyWhen);

    static EntityDef Customer() =>
        new("customers", "Customer", [Str("Customer", "name", required: true)], isAggregate: true, children: [Addresses()]);

    static EntityDef CustomerAddress()
    {
        var address = FieldDef.ForValue("address", Label.ForField("customers", "CustomerAddress", "address"),
            ValueObjectMetamodelTests.Address(), required: true);
        return new EntityDef("customers", "CustomerAddress", [Str("CustomerAddress", "label", required: true), address],
            owner: new OwnerDef("Customers.Customer", "addresses"),
            ownerField: FieldDef.ForOwner("customers", "CustomerAddress", "Customer", CustomerTarget));
    }

    [Fact]
    public void Root_lists_its_collections()
    {
        var root = Customer();
        Assert.True(root.IsAggregate);
        Assert.False(root.IsChild);
        Assert.Null(root.Owner);
        Assert.Null(root.OwnerField);
        var c = Assert.Single(root.Children);
        Assert.Equal(("addresses", "Customers.CustomerAddress"), (c.Name, c.Entity));
        Assert.Equal(new Label("customers.Customer.addresses", "Addresses"), c.Label);
        Assert.Null(c.ReadonlyWhen);
        Assert.Same(c, root.Child("addresses"));
        Assert.Null(root.Child("lines"));
        Assert.Equal(["id", "deletedAt", "name"], root.Fields.Select(f => f.Name));
    }

    [Fact]
    public void Owner_field_sits_after_deletedAt_and_is_a_platform_reference()
    {
        var child = CustomerAddress();
        Assert.True(child.IsChild);
        Assert.False(child.IsAggregate);
        Assert.Equal(new OwnerDef("Customers.Customer", "addresses"), child.Owner);
        Assert.Equal(["id", "deletedAt", "customer", "label", "address"], child.Fields.Select(f => f.Name));
        Assert.Equal(["label", "address"], child.DeclaredFields.Select(f => f.Name));
        var owner = child.OwnerField!;
        Assert.Same(owner, child.Fields[2]);
        Assert.Equal((FieldType.Ref, "customer_id", true, true, true), (owner.Type, owner.Column, owner.Required, owner.ReadOnly, owner.IsPlatform));
        Assert.Equal(CustomerTarget, owner.Target);
        Assert.Equal(["id", "deleted_at", "customer_id", "label", "address_line1", "address_line2", "address_city",
            "address_postal_code", "address_country"], child.Columns.Select(f => f.Column));
        // Every consumer that skips platform fields skips the owner too.
        Assert.Equal(["label", "address"], child.Fields.Where(f => !f.IsPlatform).Select(f => f.Name));
        Assert.Equal("label", child.DisplayField.Name);
    }

    [Fact]
    public void Owner_field_name_is_the_root_name_in_camel_case()
    {
        var target = new ReferenceTarget("Orders.SalesOrder", "orders_sales_order");
        var f = FieldDef.ForOwner("orders", "SalesOrderLine", "SalesOrder", target);
        Assert.Equal(("salesOrder", "sales_order_id"), (f.Name, f.Column));
        Assert.Equal("orders.SalesOrderLine.salesOrder", f.Label.Key);
    }

    [Fact]
    public void Collection_readonlyWhen_is_set_with_with()
    {
        var blocked = new CondCompare("status", CondOp.Eq, "Blocked");
        var root = Customer();
        var updated = root with { Children = [Addresses(blocked)] };
        Assert.Equal(blocked, updated.Children[0].ReadonlyWhen);
        Assert.Null(root.Children[0].ReadonlyWhen);
    }

    [Fact]
    public void Children_need_an_aggregate_and_unique_collection_names()
    {
        Assert.Throws<ArgumentException>(() => new EntityDef("customers", "Customer", [], children: [Addresses()]));
        Assert.Throws<ArgumentException>(() => new EntityDef("customers", "Customer", [], isAggregate: true,
            children: [Addresses(), Addresses()]));
        Assert.Throws<ArgumentException>(() => new EntityDef("customers", "Customer", []) with { Children = [Addresses()] });
    }

    [Fact]
    public void A_child_has_both_owner_and_owner_field_and_owns_nothing()
    {
        var owner = new OwnerDef("Customers.Customer", "addresses");
        var ownerField = FieldDef.ForOwner("customers", "CustomerAddress", "Customer", CustomerTarget);
        Assert.Throws<ArgumentException>(() => new EntityDef("customers", "CustomerAddress", [], owner: owner));
        Assert.Throws<ArgumentException>(() => new EntityDef("customers", "CustomerAddress", [], ownerField: ownerField));
        Assert.Throws<ArgumentException>(() => new EntityDef("customers", "CustomerAddress", [], isAggregate: true,
            owner: owner, ownerField: ownerField));
        // A declared field named like the owner field.
        Assert.Throws<ArgumentException>(() => new EntityDef("customers", "CustomerAddress", [Str("CustomerAddress", "customer")],
            owner: owner, ownerField: ownerField));
        // The owner field must be the platform reference to the owner's root.
        var plain = new FieldDef("customer", FieldType.Ref, "customer_id", Label.ForField("customers", "CustomerAddress", "customer"),
            required: true, readOnly: true, target: CustomerTarget);
        Assert.Throws<ArgumentException>(() => new EntityDef("customers", "CustomerAddress", [], owner: owner, ownerField: plain));
        Assert.Throws<ArgumentException>(() => new EntityDef("customers", "CustomerAddress", [],
            owner: new OwnerDef("Customers.Supplier", "addresses"), ownerField: ownerField));
        // Only an owner reference is a declared platform field.
        Assert.Throws<ArgumentException>(() => new FieldDef("x", FieldType.String, "x", Label.ForField("customers", "A", "x"), platform: true));
    }

    [Fact]
    public void Entities_without_the_new_keywords_are_unchanged()
    {
        var e = new EntityDef("catalogue", "Product", [Str("Product", "name")]);
        Assert.False(e.IsAggregate);
        Assert.False(e.IsChild);
        Assert.Empty(e.Children);
        Assert.Null(e.OwnerField);
        Assert.Equal(["id", "deletedAt", "name"], e.Fields.Select(f => f.Name));
        Assert.Equal(["id", "deletedAt"], e.Fields.Where(f => f.IsPlatform).Select(f => f.Name));
    }
}
