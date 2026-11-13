using Karu.Metamodel;
using Karu.Metamodel.Infra;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>Loading and building ports, contract <c>uses</c> and infra/connectors.yaml (add-connector-ports group 1). The
/// semantic checks (KARU505, KARU708, KARU929-KARU930) belong to the model rules of group 3.</summary>
public class PortLoadingTests
{
    const string Customers = "features/customers/customers.app.yaml";
    const string Binding = "infra/connectors.yaml";

    static string Fixture(string name) => Path.Combine(TestPaths.Fixtures, name);

    /// <summary>A temporary copy of a fixture that deletes itself.</summary>
    sealed class Temp : IDisposable
    {
        public string Dir { get; } = Path.Combine(Path.GetTempPath(), "karu-ports-" + Guid.NewGuid().ToString("N"));

        public Temp(string fixture)
        {
            var from = Fixture(fixture);
            foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                var to = Path.Combine(Dir, Path.GetRelativePath(from, file));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(file, to);
            }
        }

        public string Text(string file) => File.ReadAllText(Path.Combine(Dir, file));

        public Temp Edit(string file, string from, string to)
        {
            Assert.Contains(from, Text(file));
            File.WriteAllText(Path.Combine(Dir, file), Text(file).Replace(from, to));
            return this;
        }

        public void Dispose() { if (Directory.Exists(Dir)) Directory.Delete(Dir, true); }

        /// <summary>Builds without the model rules' verdict: the builder must cope with input that group 3's rules report.</summary>
        public BuildResult BuildIgnoringRuleErrors(bool schemaErrorsExpected = false)
        {
            var loaded = ModelLoader.Load(Dir);
            if (!schemaErrorsExpected) Assert.DoesNotContain(loaded.Diagnostics, d => d.Severity == Severity.Error && d.Code is Codes.UnknownKey or Codes.WrongType
                or Codes.BadPattern or Codes.MissingRequired or Codes.NotAllowedValue or Codes.OutOfRange or Codes.SchemaOther);   // schema errors would hide a builder gap
            loaded.Diagnostics.RemoveAll(d => d.Severity == Severity.Error);
            return MetamodelBuilder.Build(loaded);
        }
    }

    static BuildResult BuildValid()
    {
        var result = MetamodelBuilder.Build(Fixture("ports-valid"));
        Assert.Empty(result.Diagnostics);
        return result;
    }

    // ---- ports ----

    [Fact]
    public void Sample_port_loads()
    {
        var model = BuildValid().Model!;
        var customers = model.Features.Single(f => f.Name == "customers");
        var port = Assert.Single(customers.Ports);
        Assert.Equal("TaxRegistry", port.Name);
        Assert.Equal("customers", port.Feature);
        Assert.Equal("Customers.TaxRegistry", port.QualifiedName);
        Assert.Same(port, model.FindPort("Customers.TaxRegistry"));
        Assert.Equal(["Verify", "Ping"], port.Operations.Select(o => o.Name));

        var verify = port.Find("Verify")!;
        Assert.Equal(
            [("taxNumber", FieldType.String), ("country", FieldType.String), ("attempt", FieldType.Int), ("limit", FieldType.Decimal),
             ("strict", FieldType.Bool), ("since", FieldType.Date), ("asOf", FieldType.DateTime), ("billTo", FieldType.Value)],
            verify.Input.Select(f => (f.Name, f.Type)));
        Assert.Equal([("valid", FieldType.Bool), ("taxNumber", FieldType.String)], verify.Output.Select(f => (f.Name, f.Type)));
        Assert.All(verify.Input.Where(f => f.Type != FieldType.Value), f => { Assert.Null(f.ValueObject); Assert.Empty(f.Parts); });

        var ping = port.Find("Ping")!;   // `Ping: {}`: no input, no output
        Assert.Empty(ping.Input);
        Assert.Empty(ping.Output);
        Assert.Null(port.Find("Nope"));
    }

    [Fact]
    public void Value_object_of_another_feature()
    {
        var model = BuildValid().Model!;
        var quote = model.FindPort("Orders.Shipping")!.Find("Quote")!;
        var shipTo = Assert.Single(quote.Input);
        Assert.Equal(("shipTo", FieldType.Value, "Customers.Address"), (shipTo.Name, shipTo.Type, shipTo.ValueObject));
        Assert.Equal(["line1", "line2", "city", "postalCode", "country"], shipTo.Parts.Select(p => p.Name));
        Assert.Equal(model.FindValueObject("Customers.Address")!.Fields, shipTo.Parts);

        var billTo = model.FindPort("Customers.TaxRegistry")!.Find("Verify")!.Input.Single(f => f.Name == "billTo");
        Assert.Equal("Customers.Address", billTo.ValueObject);   // own feature, written unqualified
    }

    [Fact]
    public void Handler_uses_its_features_port()
    {
        var model = BuildValid().Model!;
        var check = model.FindContract("Customers.CheckTaxNumber")!;
        Assert.Equal(["Customers.TaxRegistry"], check.Uses);
        Assert.Equal(["Orders.Shipping", "Customers.TaxRegistry"], model.FindContract("Orders.ShipOrder")!.Uses);
    }

    [Fact]
    public void A_model_without_ports_builds_exactly_as_before()
    {
        var result = MetamodelBuilder.Build(Fixture("customers-valid"));
        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.Model!.Ports);
        Assert.Empty(result.Model.Features.Single().Ports);
        Assert.Null(result.Model.FindPort("Customers.TaxRegistry"));
        Assert.Same(ConnectorBindingDef.Empty, result.Connectors);
        Assert.Same(NotificationBindingDef.Default, result.Notifications);
    }

    // ---- bindings ----

    [Fact]
    public void Sample_binding_loads()
    {
        var result = BuildValid();
        var binding = Assert.IsType<PortBindingDef>(result.Connectors.Find("Customers.TaxRegistry"));
        Assert.Equal(["Customers.TaxRegistry", "Orders.Shipping"], result.Connectors.Bindings.Select(b => b.Port));
        Assert.Equal("FakeTaxRegistry", binding.Adapter);
        Assert.Equal(TimeSpan.FromSeconds(2.5), binding.Timeout);
        Assert.Equal([("baseUrl", SettingSource.Setting, "TaxRegistry:BaseUrl"), ("apiKey", SettingSource.Secret, "TAX_REGISTRY_API_KEY")],
            binding.Settings.Select(s => (s.Key, s.Source, s.Name)));
        Assert.Null(result.Connectors.Find("Customers.Nope"));
    }

    [Fact]
    public void Default_timeout()
    {
        var shipping = BuildValid().Connectors.Find("Orders.Shipping")!;
        Assert.Equal(TimeSpan.FromSeconds(5), shipping.Timeout);
        Assert.Equal(PortBindingDef.DefaultTimeout, shipping.Timeout);
        Assert.Empty(shipping.Settings);
    }

    [Fact]
    public void Both_setting_forms_load()
    {
        var settings = BuildValid().Connectors.Find("Customers.TaxRegistry")!.Settings;
        Assert.Contains(settings, s => s.Source == SettingSource.Setting);
        Assert.Contains(settings, s => s.Source == SettingSource.Secret);
    }

    [Fact]
    public void No_binding_file_gives_the_empty_binding()
    {
        using var temp = new Temp("ports-nobinding");
        var result = temp.BuildIgnoringRuleErrors();   // the used port without a binding is KARU708 (ConnectorBindingRuleTests)
        Assert.Empty(result.Diagnostics);
        Assert.Same(ConnectorBindingDef.Empty, result.Connectors);
        Assert.Empty(result.Connectors.Bindings);
        Assert.Equal(["Customers.CheckTaxNumber"], result.Model!.Contracts.Where(c => c.Uses.Count > 0).Select(c => c.QualifiedName));
    }

    [Fact]
    public void The_loader_keeps_the_binding_file_and_no_file_is_null()
    {
        Assert.Equal(Binding, ModelLoader.Load(Fixture("ports-valid")).Connectors!.Path);
        Assert.Null(ModelLoader.Load(Fixture("ports-nobinding")).Connectors);
    }

    [Fact]
    public void A_schema_error_in_the_binding_file_is_reported_at_the_file()
    {
        using var temp = new Temp("ports-valid");
        temp.Edit(Binding, "timeout: PT2.5S", "timeot: PT2.5S");
        var d = Assert.Single(ModelLoader.Load(temp.Dir).Diagnostics);
        Assert.Equal((Binding, Codes.UnknownKey, 4), (d.File, d.Code, d.Line));
    }

    // ---- input the rules of group 3 report: the builder must not throw ----

    [Fact]
    public void Port_fields_of_an_unknown_type_are_left_out()
    {
        using var temp = new Temp("ports-valid");
        temp.Edit(Customers, "input: { taxNumber: string, country: string, attempt: int, limit: decimal, strict: bool, since: date, asOf: datetime, billTo: Address }",
            "input: { taxNumber: string, a: Adress, b: enum, c: Customer, d: ref, e: id, f: Orders.Nothing, g: Nothing.Address, h: Customers.Address, i: string }");
        var verify = temp.BuildIgnoringRuleErrors().Model!.FindPort("Customers.TaxRegistry")!.Find("Verify")!;
        Assert.Equal(["taxNumber", "h", "i"], verify.Input.Select(f => f.Name));   // only the scalar and the known value objects remain
        Assert.Equal(FieldType.Value, verify.Input[1].Type);
    }

    [Fact]
    public void Uses_is_normalised_and_never_refused_by_the_contract()
    {
        using var temp = new Temp("ports-valid");
        temp.Edit(Customers, "uses: [TaxRegistry]", "uses: [TaxRegistry, Customers.TaxRegistry, Catalogue.Missing, Missing]");
        var model = temp.BuildIgnoringRuleErrors().Model!;
        // qualified with the own feature, repeats after qualifying dropped, unknown ports kept as written (KARU930 reports them)
        Assert.Equal(["Customers.TaxRegistry", "Catalogue.Missing", "Customers.Missing"], model.FindContract("Customers.CheckTaxNumber")!.Uses);
    }

    [Theory]
    [InlineData("{ kind: calculation, input: Customer, output: bool, uses: [TaxRegistry] }")]
    [InlineData("{ kind: rule, input: Customer, uses: [TaxRegistry] }")]
    [InlineData("{ kind: approverResolver, input: Customer, uses: [TaxRegistry] }")]
    [InlineData("{ kind: eventHandler, event: Nothing, uses: [TaxRegistry] }")]
    [InlineData("{ kind: rowFilter, entity: Customer, uses: [TaxRegistry] }")]
    public void Uses_on_another_kind_is_dropped(string contract)
    {
        using var temp = new Temp("ports-valid");
        temp.Edit(Customers, "contracts:\n", "contracts:\n  Other: " + contract + "\n");
        var built = temp.BuildIgnoringRuleErrors().Model!.FindContract("Customers.Other");
        Assert.NotNull(built);
        Assert.Empty(built.Uses);
    }

    [Theory]
    [InlineData("timeout: PT2.5S", "timeout: PT2M", 120.0)]        // out of range but a duration: kept (KARU708 reports it)
    [InlineData("timeout: PT2.5S", "timeout: soon", 5.0)]          // not a duration: the default
    [InlineData("timeout: PT2.5S", "timeout: PT", 5.0)]
    [InlineData("timeout: PT2.5S", "timeout: P99999999999D", 5.0)] // overflow: the default
    [InlineData("timeout: PT2.5S", "timeout: ''", 5.0)]
    public void A_bad_timeout_never_throws(string from, string to, double seconds)
    {
        using var temp = new Temp("ports-valid");
        temp.Edit(Binding, from, to);
        var built = temp.BuildIgnoringRuleErrors().Connectors.Find("Customers.TaxRegistry")!;
        Assert.Equal(TimeSpan.FromSeconds(seconds), built.Timeout);
    }

    [Fact]
    public void Binding_keys_are_kept_as_written_and_unusable_entries_are_left_out()
    {
        using var temp = new Temp("ports-valid");
        temp.Edit(Binding, "  Orders.Shipping:\n    adapter: FakeShipping\n",
            "  TaxRegistry:\n    adapter: Lone\n  Nope.Port:\n    adapter: Other\n  Orders.Shipping:\n    adapter: FakeShipping\n  Customers.NoAdapter:\n    timeout: PT3S\n");
        var connectors = temp.BuildIgnoringRuleErrors(schemaErrorsExpected: true).Connectors;
        Assert.Equal(["Customers.TaxRegistry", "TaxRegistry", "Nope.Port", "Orders.Shipping"], connectors.Bindings.Select(b => b.Port));
        Assert.Equal("Lone", connectors.Find("TaxRegistry")!.Adapter);   // unqualified key kept: never qualified by guessing
    }

    [Fact]
    public void A_setting_that_is_not_exactly_one_of_setting_or_secret_is_left_out()
    {
        using var temp = new Temp("ports-valid");
        temp.Edit(Binding, "apiKey: { secret: TAX_REGISTRY_API_KEY }", "apiKey: { secret: A, setting: B }");
        var settings = temp.BuildIgnoringRuleErrors(schemaErrorsExpected: true).Connectors.Find("Customers.TaxRegistry")!.Settings;
        Assert.Equal(["baseUrl"], settings.Select(s => s.Key));
    }
}
