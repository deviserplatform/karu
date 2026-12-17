using Karu.Metamodel;

namespace Karu.Data.SqlServer.Tests;

/// <summary>Code-built Customer (billing: Address) and CustomerAddress (owner customer) of the aggregate DDL tests; a copy of the
/// shapes of the shared <c>CustomerModel</c> (which this project does not link yet) that stays valid under the model rules.</summary>
internal static class SqlServerCustomerModel
{
    private static FieldDef P(string name, bool required, decimal max) =>
        new(name, FieldType.String, Naming.Column(name), Label.ForField("customers", "Address", name), required: required, max: max);

    public static ValueObjectDef Address() =>
        new("customers", "Address", [P("line1", true, 120), P("line2", false, 120), P("city", true, 80)]);

    private static FieldDef S(string entity, string name, bool required = true, bool unique = false) =>
        new(name, FieldType.String, Naming.Column(name), Label.ForField("customers", entity, name), required: required, unique: unique, max: 200);

    public static FieldDef Value(string entity, string name, ValueObjectDef vo, bool required = true) =>
        FieldDef.ForValue(name, Label.ForField("customers", entity, name), vo, required);

    public static EntityDef Customer(bool withChildren = false) =>
        new("customers", "Customer",
        [
            S("Customer", "number", unique: true),
            S("Customer", "name"),
            Value("Customer", "billing", Address()),
        ], isAggregate: withChildren,
        children: withChildren
            ? [new ChildCollectionDef("addresses", "Customers.CustomerAddress", new Label("customers.Customer.addresses", "Addresses"))]
            : null);

    public static EntityDef CustomerAddress()
    {
        var rootRef = new ReferenceTarget("Customers.Customer", "customers_customer");
        return new("customers", "CustomerAddress",
            [S("CustomerAddress", "label"), Value("CustomerAddress", "address", Address())],
            owner: new OwnerDef("Customers.Customer", "addresses"),
            ownerField: FieldDef.ForOwner("customers", "CustomerAddress", "Customer", rootRef));
    }

    /// <summary>Customer with its addresses collection, then CustomerAddress.</summary>
    public static EntityDef[] Aggregate() => [Customer(withChildren: true), CustomerAddress()];
}
