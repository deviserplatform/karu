using Karu.Metamodel;
using Karu.Metamodel.Infra;

namespace Karu.Metamodel.Tests;

/// <summary>The port and connector binding types of add-connector-ports group 1 (design D3).</summary>
public class PortMetamodelTests
{
    static FieldDef Part(string name, FieldType type = FieldType.String) =>
        new(name, type, Naming.Column(name), new Label("customers.Address." + name, name));

    static ValueObjectDef Address { get; } = new("customers", "Address", [Part("line1"), Part("city")]);

    static PortFieldDef Scalar(string name, FieldType type = FieldType.String) => new(name, type);
    static PortFieldDef Value(string name) => new(name, FieldType.Value, Address.QualifiedName, Address.Fields);

    static PortDef TaxRegistry(string feature = "customers") => new("TaxRegistry", feature,
    [
        new PortOperationDef("Verify", [Scalar("taxNumber"), Value("billTo")], [Scalar("valid", FieldType.Bool)]),
        new PortOperationDef("Ping", [], []),
    ]);

    // ---- PortDef ----

    [Fact]
    public void Port_has_a_qualified_name_and_finds_its_operations()
    {
        var port = TaxRegistry();
        Assert.Equal("Customers.TaxRegistry", port.QualifiedName);
        Assert.Equal("Customers.TaxRegistry", TaxRegistry("customers").QualifiedName);
        Assert.Equal(["Verify", "Ping"], port.Operations.Select(o => o.Name));
        Assert.Equal("Verify", port.Find("Verify")!.Name);
        Assert.Null(port.Find("verify"));
        Assert.Null(port.Find("Nope"));
    }

    [Fact]
    public void Port_copies_its_operations_and_refuses_empty_names()
    {
        var operations = new List<PortOperationDef> { new("Verify", [], []) };
        var port = new PortDef("TaxRegistry", "customers", operations);
        operations.Add(new("Other", [], []));
        Assert.Single(port.Operations);
        Assert.Throws<ArgumentException>("name", () => new PortDef("", "customers", []));
        Assert.Throws<ArgumentException>("feature", () => new PortDef("TaxRegistry", "", []));
        Assert.Throws<ArgumentException>("name", () => new PortOperationDef("", [], []));
    }

    [Fact]
    public void Operation_keeps_field_order_and_an_empty_operation_has_no_fields()
    {
        var verify = TaxRegistry().Find("Verify")!;
        Assert.Equal(["taxNumber", "billTo"], verify.Input.Select(f => f.Name));
        Assert.Equal(["valid"], verify.Output.Select(f => f.Name));
        var ping = TaxRegistry().Find("Ping")!;
        Assert.Empty(ping.Input);
        Assert.Empty(ping.Output);
    }

    // ---- PortFieldDef ----

    [Theory]
    [InlineData(FieldType.String)]
    [InlineData(FieldType.Int)]
    [InlineData(FieldType.Decimal)]
    [InlineData(FieldType.Bool)]
    [InlineData(FieldType.Date)]
    [InlineData(FieldType.DateTime)]
    public void Scalar_field_types_are_accepted(FieldType type)
    {
        var field = Scalar("x", type);
        Assert.Equal(type, field.Type);
        Assert.Null(field.ValueObject);
        Assert.Empty(field.Parts);
    }

    [Theory]
    [InlineData(FieldType.Enum)]
    [InlineData(FieldType.Ref)]
    [InlineData(FieldType.Id)]
    public void Constructor_refuses_an_enum_a_reference_and_an_id(FieldType type) =>
        Assert.Throws<ArgumentException>("type", () => new PortFieldDef("x", type));

    [Fact]
    public void Constructor_refuses_a_value_field_without_value_object_or_parts()
    {
        Assert.Throws<ArgumentException>("valueObject", () => new PortFieldDef("x", FieldType.Value));
        Assert.Throws<ArgumentException>("valueObject", () => new PortFieldDef("x", FieldType.Value, "Customers.Address"));
        Assert.Throws<ArgumentException>("valueObject", () => new PortFieldDef("x", FieldType.Value, "Customers.Address", []));
        Assert.Throws<ArgumentException>("valueObject", () => new PortFieldDef("x", FieldType.Value, null, Address.Fields));
        Assert.Throws<ArgumentException>("valueObject", () => new PortFieldDef("x", FieldType.Value, "Address", Address.Fields));   // unqualified
    }

    [Fact]
    public void Constructor_refuses_parts_or_a_value_object_on_a_scalar()
    {
        Assert.Throws<ArgumentException>("valueObject", () => new PortFieldDef("x", FieldType.String, "Customers.Address"));
        Assert.Throws<ArgumentException>("valueObject", () => new PortFieldDef("x", FieldType.String, null, Address.Fields));
        Assert.Throws<ArgumentException>("name", () => new PortFieldDef("", FieldType.String));
    }

    [Fact]
    public void A_value_field_holds_the_qualified_value_object_and_its_parts()
    {
        var field = Value("billTo");
        Assert.Equal(("billTo", FieldType.Value, "Customers.Address"), (field.Name, field.Type, field.ValueObject));
        Assert.Equal(["line1", "city"], field.Parts.Select(p => p.Name));
    }

    // ---- ContractDef.Uses ----

    static ContractDef Handler(IReadOnlyList<string>? uses) =>
        new("CheckTaxNumber", "customers", ContractKind.CommandHandler, "Customers.Customer", null, [], uses: uses);

    [Fact]
    public void A_command_handler_keeps_its_uses_in_order()
    {
        Assert.Equal(["Orders.Shipping", "Customers.TaxRegistry"], Handler(["Orders.Shipping", "Customers.TaxRegistry"]).Uses);
        Assert.Empty(Handler(null).Uses);
        Assert.Empty(Handler([]).Uses);
    }

    [Fact]
    public void Existing_callers_compile_and_have_no_uses()
    {
        var calculation = new ContractDef("IsPremium", "catalogue", ContractKind.Calculation, "Catalogue.Product", FieldType.Bool, []);
        Assert.Empty(calculation.Uses);
        var withEvent = new ContractDef("OnX", "catalogue", ContractKind.EventHandler, "", null, [], "Catalogue.X");
        Assert.Empty(withEvent.Uses);
    }

    [Fact]
    public void Uses_is_refused_on_a_rule_and_every_other_kind()
    {
        Assert.Throws<ArgumentException>("uses", () => new ContractDef("R", "customers", ContractKind.Rule, "Customers.Customer", null, [],
            uses: ["Customers.TaxRegistry"]));
        Assert.Throws<ArgumentException>("uses", () => new ContractDef("C", "customers", ContractKind.Calculation, "Customers.Customer", FieldType.Bool, [],
            uses: ["Customers.TaxRegistry"]));
        Assert.Throws<ArgumentException>("uses", () => new ContractDef("E", "customers", ContractKind.EventHandler, "", null, [], "Customers.X",
            uses: ["Customers.TaxRegistry"]));
        Assert.Throws<ArgumentException>("uses", () => new ContractDef("A", "customers", ContractKind.ApproverResolver, "Customers.Customer", null, [],
            uses: ["Customers.TaxRegistry"]));
        Assert.Throws<ArgumentException>("uses", () => new ContractDef("F", "customers", ContractKind.RowFilter, "Customers.Customer", null, [],
            uses: ["Customers.TaxRegistry"]));
        // an empty list says nothing and is allowed everywhere
        Assert.Empty(new ContractDef("R", "customers", ContractKind.Rule, "Customers.Customer", null, [], uses: []).Uses);
    }

    [Fact]
    public void Uses_is_refused_unqualified_and_repeated()
    {
        Assert.Throws<ArgumentException>("uses", () => Handler(["TaxRegistry"]));
        Assert.Throws<ArgumentException>("uses", () => Handler(["Customers.TaxRegistry", "Orders"]));
        Assert.Throws<ArgumentException>("uses", () => Handler([""]));
        Assert.Throws<ArgumentException>("uses", () => Handler(["Customers.TaxRegistry", "Customers.TaxRegistry"]));
    }

    [Fact]
    public void Uses_is_copied()
    {
        var uses = new List<string> { "Customers.TaxRegistry" };
        var contract = Handler(uses);
        uses.Add("Orders.Shipping");
        Assert.Equal(["Customers.TaxRegistry"], contract.Uses);
    }

    // ---- FeatureDef.Ports and AppModel ----

    static AppModel Model()
    {
        var customers = new FeatureDef("customers", "Customers", []) { Ports = [TaxRegistry()] };
        var orders = new FeatureDef("orders", "Orders", []) { Ports = [new PortDef("Shipping", "orders", [new PortOperationDef("Quote", [], [])])] };
        var empty = new FeatureDef("catalogue", "Catalogue", []);
        return new AppModel("shop", "Shop", [empty, customers, orders], new DataSourceDef("default", "sqlite", "data/app.db", null));
    }

    [Fact]
    public void Features_hold_ports_in_declaration_order_and_default_to_none()
    {
        var model = Model();
        Assert.Empty(model.Features[0].Ports);
        Assert.Equal(["TaxRegistry"], model.Features[1].Ports.Select(p => p.Name));
    }

    [Fact]
    public void FindPort_by_qualified_name()
    {
        var model = Model();
        Assert.Equal(["Customers.TaxRegistry", "Orders.Shipping"], model.Ports.Select(p => p.QualifiedName));
        Assert.Same(model.Features[1].Ports[0], model.FindPort("Customers.TaxRegistry"));
        Assert.Equal("Orders", Naming.PascalCase(model.FindPort("Orders.Shipping")!.Feature));
        Assert.Null(model.FindPort("TaxRegistry"));
        Assert.Null(model.FindPort("Customers.Shipping"));
    }

    // ---- ConnectorBindingDef ----

    [Fact]
    public void Empty_binding_has_no_bindings()
    {
        Assert.Empty(ConnectorBindingDef.Empty.Bindings);
        Assert.Null(ConnectorBindingDef.Empty.Find("Customers.TaxRegistry"));
        Assert.Same(ConnectorBindingDef.Empty, ConnectorBindingDef.Empty);
    }

    [Fact]
    public void Binding_finds_a_port_by_the_name_written()
    {
        var binding = new ConnectorBindingDef(
        [
            new PortBindingDef("Customers.TaxRegistry", "FakeTaxRegistry",
                [new SettingRefDef("baseUrl", SettingSource.Setting, "TaxRegistry:BaseUrl"), new SettingRefDef("apiKey", SettingSource.Secret, "TAX_REGISTRY_API_KEY")],
                TimeSpan.FromSeconds(2)),
            new PortBindingDef("Orders.Shipping", "FakeShipping", [], PortBindingDef.DefaultTimeout),
        ]);
        var found = binding.Find("Customers.TaxRegistry")!;
        Assert.Equal(("Customers.TaxRegistry", "FakeTaxRegistry", TimeSpan.FromSeconds(2)), (found.Port, found.Adapter, found.Timeout));
        Assert.Equal([("baseUrl", SettingSource.Setting, "TaxRegistry:BaseUrl"), ("apiKey", SettingSource.Secret, "TAX_REGISTRY_API_KEY")],
            found.Settings.Select(s => (s.Key, s.Source, s.Name)));
        Assert.Equal("FakeShipping", binding.Find("Orders.Shipping")!.Adapter);
        Assert.Null(binding.Find("TaxRegistry"));
        Assert.Equal(["Customers.TaxRegistry", "Orders.Shipping"], binding.Bindings.Select(b => b.Port));
    }

    [Fact]
    public void Timeout_constants()
    {
        Assert.Equal(TimeSpan.FromSeconds(5), PortBindingDef.DefaultTimeout);
        Assert.Equal(TimeSpan.FromSeconds(1), PortBindingDef.MinTimeout);
        Assert.Equal(TimeSpan.FromSeconds(30), PortBindingDef.MaxTimeout);
    }

    [Fact]
    public void Binding_constructors_refuse_nulls_and_empty_names_but_not_semantic_errors()
    {
        Assert.Throws<ArgumentNullException>(() => new ConnectorBindingDef(null!));
        Assert.Throws<ArgumentException>("port", () => new PortBindingDef("", "A", [], PortBindingDef.DefaultTimeout));
        Assert.Throws<ArgumentException>("adapter", () => new PortBindingDef("Customers.TaxRegistry", "", [], PortBindingDef.DefaultTimeout));
        Assert.Throws<ArgumentNullException>(() => new PortBindingDef("Customers.TaxRegistry", "A", null!, PortBindingDef.DefaultTimeout));
        Assert.Throws<ArgumentException>("key", () => new SettingRefDef("", SettingSource.Setting, "A:B"));
        Assert.Throws<ArgumentException>("name", () => new SettingRefDef("k", SettingSource.Secret, ""));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SettingRefDef("k", (SettingSource)9, "A"));
        // an unqualified key and a timeout out of range are the rules' business (KARU708), not the constructor's
        var odd = new PortBindingDef("TaxRegistry", "A", [], TimeSpan.FromMinutes(2));
        Assert.Equal(TimeSpan.FromMinutes(2), odd.Timeout);
    }

    [Fact]
    public void The_application_model_holds_no_binding()
    {
        Assert.DoesNotContain(typeof(AppModel).GetProperties(), p => p.PropertyType.Namespace == "Karu.Metamodel.Infra");
        Assert.DoesNotContain(typeof(FeatureDef).GetProperties(), p => p.PropertyType.FullName!.Contains("ConnectorBindingDef"));
    }
}
