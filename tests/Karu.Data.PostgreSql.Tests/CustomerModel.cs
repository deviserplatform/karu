using Karu.Metamodel;

namespace Karu.Data.PostgreSql.Tests;

internal enum RegionPart { None, Optional, Required }

/// <summary>Code-built Customer (billing: Address) and CustomerAddress (owner customer) of the aggregate migration tests;
/// a copy of the shapes in design D12 that stays valid under the model rules.</summary>
internal static class CustomerModel
{
    private static FieldDef P(string name, bool required, decimal? max = null, string? renamedFrom = null) =>
        new(name, FieldType.String, Naming.Column(name), Label.ForField("customers", "Address", name), required: required, max: max,
            renamedFrom: renamedFrom);

    public static ValueObjectDef Address(RegionPart region = RegionPart.None, bool line2 = true, string? cityRenamedFrom = null,
        string city = "city") =>
        new("customers", "Address",
        [
            P("line1", true, 120),
            .. line2 ? [P("line2", false, 120)] : Array.Empty<FieldDef>(),
            P(city, true, 80, cityRenamedFrom),
            .. region == RegionPart.None ? Array.Empty<FieldDef>() : [P("region", region == RegionPart.Required, 40)],
        ]);

    private static FieldDef S(string entity, string name, bool required = true, bool unique = false) =>
        new(name, FieldType.String, Naming.Column(name), Label.ForField("customers", entity, name), required: required, unique: unique, max: 200);

    public static FieldDef Value(string entity, string name, ValueObjectDef vo, bool required = true, string? renamedFrom = null) =>
        FieldDef.ForValue(name, Label.ForField("customers", entity, name), vo, required, renamedFrom: renamedFrom);

    public static EntityDef Customer(ValueObjectDef? vo = null, string billing = "billing", string? billingRenamedFrom = null,
        bool aggregate = false, bool withChildren = false) =>
        new("customers", "Customer",
        [
            S("Customer", "number", unique: true),
            S("Customer", "name"),
            Value("Customer", billing, vo ?? Address(), renamedFrom: billingRenamedFrom),
        ], isAggregate: aggregate || withChildren,
        children: withChildren
            ? [new ChildCollectionDef("addresses", "Customers.CustomerAddress", new Label("customers.Customer.addresses", "Addresses"))]
            : null);

    public static EntityDef CustomerAddress(ValueObjectDef? vo = null, bool note = false)
    {
        var rootRef = new ReferenceTarget("Customers.Customer", "customers_customer");
        return new("customers", "CustomerAddress",
            [
                S("CustomerAddress", "label"),
                Value("CustomerAddress", "address", vo ?? Address()),
                .. note ? [S("CustomerAddress", "note", required: false)] : Array.Empty<FieldDef>(),
            ],
            owner: new OwnerDef("Customers.Customer", "addresses"),
            ownerField: FieldDef.ForOwner("customers", "CustomerAddress", "Customer", rootRef));
    }

    /// <summary>CustomerAddress as a plain entity of an older model (no owner).</summary>
    public static EntityDef PlainAddress() =>
        new("customers", "CustomerAddress", [S("CustomerAddress", "label"), Value("CustomerAddress", "address", Address())]);

    /// <summary>CustomerAddress owned by a Supplier collection instead (a move to another root).</summary>
    public static EntityDef SupplierAddress() =>
        new("customers", "CustomerAddress", [S("CustomerAddress", "label"), Value("CustomerAddress", "address", Address())],
            owner: new OwnerDef("Customers.Supplier", "addresses"),
            ownerField: FieldDef.ForOwner("customers", "CustomerAddress", "Supplier", new ReferenceTarget("Customers.Supplier", "customers_supplier")));

    /// <summary>Customer with its addresses collection, then CustomerAddress.</summary>
    public static EntityDef[] Aggregate(ValueObjectDef? vo = null, bool note = false) =>
        [Customer(vo, withChildren: true), CustomerAddress(vo, note)];
}
