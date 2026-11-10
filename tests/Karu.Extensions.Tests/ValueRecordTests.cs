using System.Text.Json;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using ContractKind = Karu.Extensions.Sdk.ContractKind;

namespace Karu.Extensions.Tests;

// Contracts of this test assembly, bound by hand to code-built schemas (no attribute: the matcher never binds them).

/// <summary>Refuses a billing country XX, reading the nested value.</summary>
public sealed class RefusesCountryXx : Rule
{
    public override RuleResult Check(EntityRecord record) =>
        record.GetValueObject("billing")?.Get<string>("country") == "XX"
            ? RuleResult.Fail("billing.country", "We do not ship to XX.")
            : RuleResult.Ok;
}

/// <summary>Reports a rule error at a part the value object does not have.</summary>
public sealed class ReportsAtTown : Rule
{
    public override RuleResult Check(EntityRecord record) => RuleResult.Fail("billing.town", "No such part.");
}

/// <summary>Sets billing to a whole nested object (a dictionary of parts), then to a ValueRecord.</summary>
public sealed class SetsBilling(object? billing) : CommandHandler
{
    public override HandlerResult Handle(EntityRecord record, EntityRecord input) => HandlerResult.Ok.Set("billing", billing);
}

/// <summary>Creates a customer with a nested billing value.</summary>
public sealed class CreatesCustomerWithBilling(object? billing) : EventSubscriber
{
    public override SubscriberResult Handle(EventRecord e) =>
        SubscriberResult.Ok.Create("Customer", new Dictionary<string, object?> { ["name"] = "Ada", ["billing"] = billing });
}

/// <summary>Value fields in the SDK record, the schema map and the invoker (add-children-and-value-objects group 8).</summary>
public sealed class ValueRecordTests
{
    static FieldDef Part(string vo, string name, FieldType type = FieldType.String, bool required = false, string[]? values = null) =>
        new(name, type, Naming.Column(name), Label.ForField("customers", vo, name), required: required, enumValues: values);

    static readonly ValueObjectDef Address = new("customers", "Address",
    [
        Part("Address", "line1", required: true),
        Part("Address", "city", required: true),
        Part("Address", "country", required: true),
        Part("Address", "floor", FieldType.Int),
        Part("Address", "movedIn", FieldType.Date),
        Part("Address", "kind", FieldType.Enum, values: ["Home", "Work"]),
    ]);

    static FieldDef S(string entity, string name) =>
        new(name, FieldType.String, Naming.Column(name), Label.ForField("customers", entity, name));

    static FieldDef Billing(string entity, string name, bool required) =>
        FieldDef.ForValue(name, Label.ForField("customers", entity, name), Address, required);

    static readonly EntityDef Customer = new("customers", "Customer",
        [S("Customer", "name"), Billing("Customer", "billing", true), Billing("Customer", "shipping", false)],
        isAggregate: true,
        children: [new ChildCollectionDef("addresses", "Customers.CustomerAddress", new Label("customers.Customer.addresses", "Addresses"))]);

    static readonly EntityDef CustomerAddress = new("customers", "CustomerAddress",
        [S("CustomerAddress", "label"), Billing("CustomerAddress", "address", true)],
        owner: new OwnerDef("Customers.Customer", "addresses"),
        ownerField: FieldDef.ForOwner("customers", "CustomerAddress", "Customer", new ReferenceTarget("Customers.Customer", "customers_customer")));

    static EntitySchema CustomerSchema => SchemaMap.Entity(Customer);

    static readonly Dictionary<string, object?> Berlin = new()
    {
        ["line1"] = "Main 1", ["city"] = "Berlin", ["country"] = "DE", ["floor"] = 3, ["movedIn"] = new DateOnly(2026, 3, 1), ["kind"] = "Home",
    };

    static EntityRecord CustomerRecord(object? billing, object? shipping = null) =>
        EntityRecord.Create(CustomerSchema, new Dictionary<string, object?> { ["name"] = "Ada", ["billing"] = billing, ["shipping"] = shipping });

    // --- schema map ---

    [Fact]
    public void SchemaMapGivesAValueFieldItsValueObjectAndParts()
    {
        var billing = CustomerSchema.Find("billing")!;
        Assert.Equal(FieldKind.Value, billing.Kind);
        Assert.Equal("Customers.Address", billing.ValueObject);
        Assert.Equal(["line1", "city", "country", "floor", "movedIn", "kind"], billing.Parts!.Select(p => p.Name));
        Assert.Equal([FieldKind.String, FieldKind.String, FieldKind.String, FieldKind.Int, FieldKind.Date, FieldKind.Enum], billing.Parts!.Select(p => p.Kind));
        Assert.Null(CustomerSchema.Find("name")!.Parts);
        Assert.Same(billing.Parts![1], billing.Part("city"));
        Assert.Null(billing.Part("town"));
    }

    [Fact]
    public void ARootSchemaHasItsFieldsAndNoCollections()
    {
        Assert.Equal(["id", "name", "billing", "shipping"], CustomerSchema.Fields.Select(f => f.Name));
        Assert.False(CustomerSchema.HasField("addresses"));
    }

    [Fact]
    public void AChildSchemaLeavesOutItsOwnerField()
    {
        Assert.Equal("customer", CustomerAddress.OwnerField!.Name);
        var schema = SchemaMap.Entity(CustomerAddress);
        Assert.Equal(["id", "label", "address"], schema.Fields.Select(f => f.Name));
        Assert.False(schema.HasField("customer"));
        Assert.Equal(FieldKind.Value, schema.Find("address")!.Kind);
    }

    [Fact]
    public void FieldSchemaChecksItsValueParts()
    {
        var scalar = new FieldSchema("city", FieldKind.String);
        Assert.Throws<ArgumentException>(() => new FieldSchema("billing", FieldKind.Value));
        Assert.Throws<ArgumentException>(() => new FieldSchema("billing", FieldKind.Value, false, "Customers.Address"));
        Assert.Throws<ArgumentException>(() => new FieldSchema("billing", FieldKind.Value, false, null, [scalar]));
        Assert.Throws<ArgumentException>(() => new FieldSchema("billing", FieldKind.Value, false, "Customers.Address", [scalar, scalar]));
        Assert.Throws<ArgumentException>(() => new FieldSchema("billing", FieldKind.Value, false, "Customers.Address", [new FieldSchema("x", FieldKind.Ref)]));
        Assert.Throws<ArgumentException>(() => new FieldSchema("billing", FieldKind.Value, false, "Customers.Address", [new FieldSchema("x", FieldKind.Value, false, "A.B", [scalar])]));
        Assert.Throws<ArgumentException>(() => new FieldSchema("name", FieldKind.String, false, "Customers.Address"));
        Assert.Throws<ArgumentException>(() => new ContractSchema("Customers.X", ContractKind.Calculation, CustomerSchema, FieldKind.Value));
    }

    [Fact]
    public void EventAndCommandSchemasCannotHoldAValueField()
    {
        var billing = CustomerSchema.Find("billing")!;
        var schema = new EntitySchema("Customers.Moved", [billing]);
        Assert.Throws<ArgumentException>(() => new ContractSchema("Customers.OnMoved", ContractKind.EventHandler, schema, null,
            targets: new SubscriberTargets("customers", "Customers", [CustomerSchema], [])));
    }

    // --- the untyped record ---

    [Fact]
    public void ARecordReadsTypedPartsOfItsValueObject()
    {
        var record = CustomerRecord(Berlin);
        var billing = record.GetValueObject("billing")!;
        Assert.Equal("Customers.Address", billing.ValueObject);
        Assert.Equal("Berlin", billing.Get<string>("city"));
        Assert.Equal(3, billing.Get<int>("floor"));
        Assert.Equal(3, billing.Get<int?>("floor"));
        Assert.Equal(new DateOnly(2026, 3, 1), billing.Get<DateOnly>("movedIn"));
        Assert.Equal("Home", billing.Get<string>("kind"));
        Assert.False(billing.IsNull("city"));
        Assert.Equal(["line1", "city", "country", "floor", "movedIn", "kind"], billing.ToDictionary().Keys);
        Assert.Same(billing, record.Get<ValueRecord>("billing"));
        Assert.False(record.IsNull("billing"));
    }

    [Fact]
    public void AValueFieldWithoutValueIsNull()
    {
        var record = CustomerRecord(Berlin);
        Assert.Null(record.GetValueObject("shipping"));
        Assert.True(record.IsNull("shipping"));
        Assert.Null(record.Get<ValueRecord?>("shipping"));
    }

    [Fact]
    public void AMissingPartIsNullAndANullPartCannotBeReadAsAValueType()
    {
        var billing = CustomerRecord(new Dictionary<string, object?> { ["line1"] = "Main 1", ["city"] = "Berlin", ["country"] = "DE" }).GetValueObject("billing")!;
        Assert.True(billing.IsNull("floor"));
        Assert.Null(billing.Get<int?>("floor"));
        var e = Assert.Throws<FieldTypeException>(() => billing.Get<int>("floor"));
        Assert.Equal("Customers.Address.floor is null; read it as Int32? instead.", e.Message);
    }

    [Fact]
    public void AnUnknownPartNamesTheValueObjectSuggestsAndListsTheParts()
    {
        var billing = CustomerRecord(Berlin).GetValueObject("billing")!;
        var e = Assert.Throws<UnknownFieldException>(() => billing.Get<string>("citty"));
        Assert.Equal("Value object 'Customers.Address' has no field 'citty'. Did you mean 'city'? Known fields: line1, city, country, floor, movedIn, kind.", e.Message);
        Assert.Equal("city", e.Suggestion);
        var far = Assert.Throws<UnknownFieldException>(() => billing.IsNull("town"));
        Assert.Contains("Address", far.Message);
        Assert.DoesNotContain("Did you mean", far.Message);
        Assert.Contains("Known fields: line1, city, country, floor, movedIn, kind.", far.Message);
        // The entity's own message is unchanged.
        Assert.StartsWith("Entity 'Customers.Customer' has no field", Assert.Throws<UnknownFieldException>(() => CustomerRecord(Berlin).Get<string>("nam")).Message);
    }

    [Fact]
    public void AWronglyTypedPartReadNamesTheType()
    {
        var billing = CustomerRecord(Berlin).GetValueObject("billing")!;
        var e = Assert.Throws<FieldTypeException>(() => billing.Get<int>("city"));
        Assert.Equal("Customers.Address.city is string; read it as String, not as Int32.", e.Message);
    }

    [Fact]
    public void AValueFieldIsReadWithGetValueObject()
    {
        var record = CustomerRecord(Berlin);
        var e = Assert.Throws<FieldTypeException>(() => record.Get<string>("billing"));
        Assert.Equal("Customers.Customer.billing is value; read it with GetValueObject(\"billing\"), not as String.", e.Message);
        var f = Assert.Throws<FieldTypeException>(() => record.GetValueObject("name"));
        Assert.Contains("GetValueObject() reads value fields only", f.Message);
        Assert.Throws<UnknownFieldException>(() => record.GetValueObject("biling"));
    }

    // --- wire ---

    [Fact]
    public void TheWireJsonCarriesTheValueFieldAsANestedObject()
    {
        var json = CustomerRecord(Berlin).ToJson();
        Assert.Equal("""{"id":null,"name":"Ada","billing":{"line1":"Main 1","city":"Berlin","country":"DE","floor":3,"movedIn":"2026-03-01","kind":"Home"},"shipping":null}""",
            json.GetRawText());
    }

    [Fact]
    public void ANestedWireObjectReadsBackAndRoundTrips()
    {
        var json = CustomerRecord(Berlin, new Dictionary<string, object?> { ["line1"] = "Dock 2", ["city"] = "Kiel", ["country"] = "DE" }).ToJson();
        var back = EntityRecord.FromJson(CustomerSchema, json);
        Assert.Equal("Kiel", back.GetValueObject("shipping")!.Get<string>("city"));
        Assert.Null(back.GetValueObject("shipping")!.Get<int?>("floor"));
        Assert.Equal(json.GetRawText(), back.ToJson().GetRawText());
    }

    [Fact]
    public void ANestedWireObjectIsReadStrictly()
    {
        using var unknown = JsonDocument.Parse("""{"name":"Ada","billing":{"city":"Berlin","town":"x"}}""");
        Assert.Contains("Value object 'Customers.Address' has no field 'town'", Assert.Throws<UnknownFieldException>(() => EntityRecord.FromJson(CustomerSchema, unknown.RootElement)).Message);
        using var notObject = JsonDocument.Parse("""{"billing":"Berlin"}""");
        Assert.Contains("must be a JSON object of its parts", Assert.Throws<WireFormatException>(() => EntityRecord.FromJson(CustomerSchema, notObject.RootElement)).Message);
        using var badPart = JsonDocument.Parse("""{"billing":{"floor":"high"}}""");
        Assert.Equal("Customers.Customer.billing: floor: an int value must be a JSON integer, not String \"high\"",
            Assert.Throws<WireFormatException>(() => EntityRecord.FromJson(CustomerSchema, badPart.RootElement)).Message);
    }

    [Fact]
    public void AValueRecordOfAnotherValueObjectOrWrongPartTypeIsRefused()
    {
        Assert.Throws<UnknownFieldException>(() => CustomerRecord(new Dictionary<string, object?> { ["town"] = "x" }));
        Assert.Throws<FieldTypeException>(() => CustomerRecord(new Dictionary<string, object?> { ["floor"] = "high" }));
        Assert.Throws<FieldTypeException>(() => CustomerRecord("Berlin"));
        var other = new FieldSchema("billing", FieldKind.Value, false, "Customers.Other", [new FieldSchema("city", FieldKind.String)]);
        var foreign = ValueRecord.Create(other, new Dictionary<string, object?> { ["city"] = "x" });
        Assert.Throws<FieldTypeException>(() => CustomerRecord(foreign));
    }

    // --- invoker ---

    static InvocationResult Run(InProcessInvoker invoker, string contract, JsonElement input) =>
        invoker.InvokeAsync(contract, input).GetAwaiter().GetResult();

    static InProcessInvoker Invoker(string name, ContractKind kind, object implementation, IReadOnlyDictionary<string, EntitySchema>? commands = null,
        SubscriberTargets? targets = null, EntitySchema? input = null)
        => new([new BoundContract(new ContractSchema(name, kind, input ?? CustomerSchema, null, commands, targets), implementation)]);

    [Fact]
    public void ARuleReadsTheNestedBillingCountry()
    {
        var invoker = Invoker("Customers.RefusesCountryXx", ContractKind.Rule, new RefusesCountryXx());
        var bad = CustomerRecord(new Dictionary<string, object?>(Berlin) { ["country"] = "XX" }).ToJson();
        var result = Run(invoker, "Customers.RefusesCountryXx", bad);
        Assert.Null(result.Failure);
        Assert.False(result.Valid);
        var error = Assert.Single(result.Errors);
        Assert.Equal(("billing.country", "We do not ship to XX."), (error.Field, error.Message));
        Assert.True(Run(invoker, "Customers.RefusesCountryXx", CustomerRecord(Berlin).ToJson()).Valid);
    }

    [Fact]
    public void ARuleErrorMayNameAPartButNotAnUnknownOne()
    {
        var invoker = Invoker("Customers.ReportsAtTown", ContractKind.Rule, new ReportsAtTown());
        var result = Run(invoker, "Customers.ReportsAtTown", CustomerRecord(Berlin).ToJson());
        Assert.Contains("reported an error on 'billing.town', which 'Customers.Customer' does not have", result.Failure);
        Assert.True(CustomerSchema.HasFieldPath("billing.city"));
        Assert.True(CustomerSchema.HasFieldPath("billing"));
        Assert.False(CustomerSchema.HasFieldPath("billing.town"));
        Assert.False(CustomerSchema.HasFieldPath("name.city"));
        Assert.False(CustomerSchema.HasFieldPath(".city"));
    }

    static InvocationResult Handle(object? billing)
    {
        var commands = new Dictionary<string, EntitySchema> { ["Customers.Move"] = new("Customers.Move", []) };
        var invoker = Invoker("Customers.MoveHandler", ContractKind.CommandHandler, new SetsBilling(billing), commands);
        var input = new HandlerInput("Customers.Move", CustomerRecord(Berlin), EntityRecord.Create(commands["Customers.Move"], new Dictionary<string, object?>()));
        return Run(invoker, "Customers.MoveHandler", input.ToJson());
    }

    [Fact]
    public void AHandlerChangeToAValueFieldIsTheWholeNestedObject()
    {
        foreach (var billing in new object[]
                 {
                     new Dictionary<string, object?> { ["line1"] = "Dock 2", ["city"] = "Kiel", ["country"] = "DE", ["floor"] = 1 },
                     CustomerRecord(new Dictionary<string, object?> { ["line1"] = "Dock 2", ["city"] = "Kiel", ["country"] = "DE", ["floor"] = 1 }).GetValueObject("billing")!,
                 })
        {
            var result = Handle(billing);
            Assert.Null(result.Failure);
            var (name, json) = Assert.Single(result.Changes);
            Assert.Equal("billing", name);
            Assert.Equal("""{"line1":"Dock 2","city":"Kiel","country":"DE","floor":1,"movedIn":null,"kind":null}""", json.GetRawText());
        }
        var cleared = Handle(null);
        Assert.Equal(JsonValueKind.Null, Assert.Single(cleared.Changes).Value.ValueKind);
    }

    [Fact]
    public void AHandlerChangeToAValueFieldMustFit()
    {
        Assert.Contains("the handler set 'billing' to a String, but 'billing' is a value field of Customers.Address; give a ValueRecord or a dictionary of its parts, or null",
            Handle("Kiel").Failure);
        Assert.Contains("Value object 'Customers.Address' has no field 'town'", Handle(new Dictionary<string, object?> { ["town"] = "x" }).Failure);
        Assert.Contains("floor", Handle(new Dictionary<string, object?> { ["floor"] = "high" }).Failure);
    }

    [Fact]
    public void ASubscriberCreateMayCarryAValueField()
    {
        var targets = new SubscriberTargets("customers", "Customers", [CustomerSchema], []);
        var moved = new EntitySchema("Customers.Moved", [new FieldSchema("note", FieldKind.String)]);
        var invoker = new InProcessInvoker([new BoundContract(
            new ContractSchema("Customers.OnMoved", ContractKind.EventHandler, moved, null, targets: targets),
            new CreatesCustomerWithBilling(new Dictionary<string, object?> { ["line1"] = "Dock 2", ["city"] = "Kiel", ["country"] = "DE" }))]);
        var e = EventRecord.Create(moved, "Customers.Customer", 7, new Dictionary<string, object?>());
        var result = Run(invoker, "Customers.OnMoved", SubscriberInput.Write(e));
        Assert.Null(result.Failure);
        var create = Assert.IsType<WriteRequest.Create>(Assert.Single(result.Writes));
        Assert.Equal("Customers.Customer", create.Entity);
        Assert.Equal(["name", "billing"], create.Values.Select(v => v.Key));
        Assert.Equal("""{"line1":"Dock 2","city":"Kiel","country":"DE","floor":null,"movedIn":null,"kind":null}""", create.Values[1].Value.GetRawText());
    }
}
