using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>Loads the ports-* fixtures of add-connector-ports group 3 and reads their diagnostics. Each fixture's
/// expected.txt pins the exact set; the tests pin code, position and the design D4 message.</summary>
internal static class PortFixtures
{
    public const string Customers = "features/customers/customers.app.yaml";
    public const string Orders = "features/orders/orders.app.yaml";
    public const string Binding = "infra/connectors.yaml";

    public static List<Diagnostic> Errors(string fixture) =>
        ModelLoader.Load(Path.Combine(TestPaths.Fixtures, fixture)).Diagnostics.Where(d => d.Severity == Severity.Error).ToList();

    /// <summary>The only diagnostic of the model, checked for code, file, line and column; returns its message.</summary>
    public static string Only(string fixture, string code, string file, int line, int col) => Single(Errors(fixture), code, file, line, col);

    public static string Single(IEnumerable<Diagnostic> all, string code, string file, int line, int col)
    {
        var d = Assert.Single(all, x => x.Code == code && x.File == file && x.Line == line && x.Col == col);
        return d.Message;
    }
}

/// <summary>Port declarations: KARU929, KARU305, KARU505 (add-connector-ports design D4, spec connector-ports).</summary>
public class PortRuleTests
{
    const string C = PortFixtures.Customers;

    [Fact]
    public void Valid_fixture_has_no_diagnostics() =>
        Assert.Empty(ModelLoader.Load(Path.Combine(TestPaths.Fixtures, "ports-valid")).Diagnostics);

    [Fact]
    public void Port_named_like_an_entity_is_KARU505_at_the_port_name() =>
        Assert.Equal("'Customer' is already an entity in this feature; ports share the element namespace, so rename the port",
            PortFixtures.Only("ports-name-clash", Codes.DuplicateElementName, C, 18, 3));

    [Fact]
    public void Misspelt_value_object_is_KARU929_with_did_you_mean()
    {
        var all = PortFixtures.Errors("ports-type-misspelt");
        Assert.Equal("'Adress' is not a port field type (did you mean 'Address'?); use string, int, decimal, bool, date, datetime or a value object.",
            PortFixtures.Single(all, Codes.PortDeclaration, C, 22, 135));
        Assert.Single(all);
    }

    [Fact]
    public void Entity_as_a_port_type_is_KARU929()
    {
        var all = PortFixtures.Errors("ports-type-entity");
        Assert.Equal("'Customer' is an entity; port fields take scalar types and value objects only (ADR-0026).",
            PortFixtures.Single(all, Codes.PortDeclaration, C, 23, 29));
        Assert.Single(all);
    }

    [Fact]
    public void Enum_and_ref_as_types_are_KARU929()
    {
        var all = PortFixtures.Errors("ports-type-enum-ref");
        Assert.Equal("'enum' is not a port field type; use string, int, decimal, bool, date, datetime or a value object.",
            PortFixtures.Single(all, Codes.PortDeclaration, C, 22, 63));
        Assert.Equal("'ref' is not a port field type; use string, int, decimal, bool, date, datetime or a value object.",
            PortFixtures.Single(all, Codes.PortDeclaration, C, 22, 106));
        Assert.Equal(2, all.Count);
    }

    [Fact]
    public void Unknown_feature_of_a_qualified_value_object_uses_the_resolver_wording_with_KARU929() =>
        Assert.Equal("value object 'Custmers.Address' is not declared in Custmers; there is no feature 'Custmers', did you mean 'Customers.Address'?",
            PortFixtures.Only("ports-type-unknown-feature", Codes.PortDeclaration, PortFixtures.Orders, 11, 26));

    [Fact]
    public void Value_object_of_another_feature_must_be_qualified() =>
        Assert.Equal("value object 'Address' is not declared in Orders; 'Address' is a value object of feature 'Customers', so write 'Customers.Address'",
            PortFixtures.Only("ports-type-other-feature-unqualified", Codes.PortDeclaration, PortFixtures.Orders, 11, 26));

    [Fact]
    public void CamelCase_port_name_PascalCase_field_and_lowercase_operation_are_KARU305()
    {
        var all = PortFixtures.Errors("ports-casing");
        Assert.Equal("port name 'taxCheck' must be PascalCase, e.g. TaxCheck", PortFixtures.Single(all, Codes.NameCasing, C, 18, 3));
        Assert.Equal("operation name 'verify' must be PascalCase, e.g. Verify", PortFixtures.Single(all, Codes.NameCasing, C, 21, 7));
        Assert.Equal("field names are camelCase, e.g. taxNumber; 'TaxNumber' is not", PortFixtures.Single(all, Codes.NameCasing, C, 22, 18));
        Assert.Equal(3, all.Count);
    }

    [Fact]
    public void Invalid_ports_uses_and_bindings_together_load_with_diagnostics_and_never_throw()
    {
        var dir = Path.Combine(TestPaths.Fixtures, "ports-combined-invalid");
        var loaded = ModelLoader.Load(dir);
        Assert.True(loaded.HasErrors);
        Assert.Equal(["KARU305", "KARU305", "KARU305", "KARU505", "KARU708", "KARU708", "KARU929", "KARU929", "KARU930", "KARU930", "KARU930"],
            loaded.Diagnostics.Select(d => d.Code).Order().ToList());
        var built = MetamodelBuilder.Build(dir);   // a model with errors is not built, and building does not throw
        Assert.Null(built.Model);
        Assert.Equal(loaded.Diagnostics.Count, built.Diagnostics.Count);
    }
}
