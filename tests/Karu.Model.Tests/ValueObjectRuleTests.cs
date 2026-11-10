using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>Value-object rules (add-children-and-value-objects group 2, design D4): names, unknown value objects, scalar-only places, flattened column clashes and part rules. Fixtures vo-* copy the customers-valid model (design D12) with one change each.</summary>
public class ValueObjectRuleTests
{
    static string Fixture(string name) => Path.Combine(TestPaths.Fixtures, name);

    /// <summary>Every row is one diagnostic of the fixture: its code, position (line, column) and exact message. The
    /// fixture's expected.txt (checked by ModelLoaderTests) pins the full set.</summary>
    [Theory]
    [InlineData("vo-column-clash", "customers.app.yaml", 19, 7, Codes.StorageCollision, "field 'billingCity' maps to column 'billing_city', which field 'billing.city' already uses; rename one of them")]
    [InlineData("vo-column-clash-reversed", "customers.app.yaml", 19, 7, Codes.StorageCollision, "field 'billing.city' maps to column 'billing_city', which field 'billingCity' already uses; rename one of them")]
    [InlineData("vo-command-input", "customers.app.yaml", 39, 66, Codes.ValueFieldMisuse, "'shipTo' is a value field; command inputs take scalar fields only")]
    [InlineData("vo-event-payload", "customers.app.yaml", 37, 15, Codes.ValueFieldMisuse, "'billing' is a value field; events take scalar fields only")]
    [InlineData("vo-field-kinds", "customers.app.yaml", 18, 38, Codes.TypeOrRef, "field 'billing' needs exactly one of type, ref or value")]
    [InlineData("vo-field-kinds", "customers.app.yaml", 19, 38, Codes.TypeOrRef, "field 'shipping' needs exactly one of type, ref or value")]
    [InlineData("vo-field-kinds", "customers.app.yaml", 20, 7, Codes.TypeOrRef, "field 'neither' needs exactly one of type, ref or value")]
    [InlineData("vo-name-casing", "customers.app.yaml", 9, 3, Codes.NameCasing, "value object name 'geo_point' must be PascalCase, e.g. GeoPoint")]
    [InlineData("vo-name-clash-command", "customers.app.yaml", 41, 3, Codes.DuplicateElementName, "'Address' is already a value object in this feature; entities, queries, pages and commands of a feature need unique names, so rename the command")]
    [InlineData("vo-name-clash-entity", "customers.app.yaml", 2, 3, Codes.DuplicateElementName, "'Address' is already an entity (declared at line 30) in this feature; entities, queries, commands and value objects of a feature need unique names, so rename the value object")]
    [InlineData("vo-name-clash-query", "customers.app.yaml", 2, 3, Codes.DuplicateElementName, "'Address' is already a query (declared at line 31) in this feature; entities, queries, commands and value objects of a feature need unique names, so rename the value object")]
    [InlineData("vo-part-rules", "customers.app.yaml", 11, 7, Codes.EnumNeedsValues, "an enum field needs 'values', e.g. values: [Draft, Published]; add them to 'kind'")]
    [InlineData("vo-part-rules", "customers.app.yaml", 12, 7, Codes.NameCasing, "field names are camelCase, e.g. badName; 'Bad_Name' is not")]
    [InlineData("vo-part-rules", "customers.app.yaml", 13, 52, Codes.ScaleExceedsPrecision, "scale 5 is larger than precision 4; scale must be between 0 and the precision")]
    [InlineData("vo-part-rules", "customers.app.yaml", 14, 58, Codes.DefaultValue, "the default 'Medium' of 'mode' is not one of its values: Fast, Slow")]
    [InlineData("vo-part-rules", "customers.app.yaml", 15, 42, Codes.RenameHint, "a field cannot be renamed from itself; remove 'renamedFrom' from 'old1'")]
    [InlineData("vo-sets", "customers.app.yaml", 43, 13, Codes.ValueFieldMisuse, "'billing' is a value field; cannot be set by sets")]
    [InlineData("vo-state-machine-on-value-field", "customers.app.yaml", 31, 3, Codes.StateMachineTarget, "a state machine needs an enum field, but 'Customer.billing' is a value field; use an enum field with values and a default")]
    [InlineData("vo-unique", "customers.app.yaml", 18, 54, Codes.ValueFieldMisuse, "'billing' is a value field; cannot be unique")]
    [InlineData("vo-unknown", "customers.app.yaml", 18, 29, Codes.ValueObjectUnresolved, "value object 'Adress' is not declared in Customers; did you mean 'Address'?")]
    [InlineData("vo-unknown-feature", "customers.app.yaml", 18, 29, Codes.ValueObjectUnresolved, "value object 'Nowhere.Address' is not declared in Nowhere; there is no feature 'Nowhere'. Features: Customers")]
    [InlineData("vo-unknown-no-suggestion", "customers.app.yaml", 18, 29, Codes.ValueObjectUnresolved, "value object 'Postal' is not declared in Customers. Value objects: Address")]
    [InlineData("vo-unknown-other-feature-unqualified", "sales.app.yaml", 5, 24, Codes.ValueObjectUnresolved, "value object 'Address' is not declared in Sales; 'Address' is a value object of feature 'Customers', so write 'Customers.Address'")]
    [InlineData("vo-value-field-keys", "customers.app.yaml", 18, 38, Codes.ValueFieldMisuse, "'billing' is a value field; only required and renamedFrom apply, and 'max' belongs on the parts of the value object")]
    [InlineData("vo-value-field-keys", "customers.app.yaml", 18, 46, Codes.ValueFieldMisuse, "'billing' is a value field; only required and renamedFrom apply, and 'default' belongs on the parts of the value object")]
    public void Fixture_reports_the_diagnostic(string fixture, string file, int line, int col, string code, string message)
    {
        var found = ModelLoader.Load(Fixture(fixture)).Diagnostics.Where(d => d.Code == code && d.Line == line && d.Col == col).ToList();
        var d = Assert.Single(found);
        Assert.Equal(Severity.Error, d.Severity);
        Assert.EndsWith(file, d.File);
        Assert.Equal(message, d.Message);
    }

    /// <summary>The builder throws on input these rules must catch; with the rules' errors it is never reached and
    /// returns the diagnostics instead.</summary>
    [Theory]
    [InlineData("vo-column-clash")]
    [InlineData("vo-column-clash-reversed")]
    [InlineData("vo-command-input")]
    [InlineData("vo-event-payload")]
    [InlineData("vo-field-kinds")]
    [InlineData("vo-name-casing")]
    [InlineData("vo-name-clash-command")]
    [InlineData("vo-name-clash-entity")]
    [InlineData("vo-name-clash-query")]
    [InlineData("vo-part-rules")]
    [InlineData("vo-sets")]
    [InlineData("vo-state-machine-on-value-field")]
    [InlineData("vo-unique")]
    [InlineData("vo-unknown")]
    [InlineData("vo-unknown-feature")]
    [InlineData("vo-unknown-no-suggestion")]
    [InlineData("vo-unknown-other-feature-unqualified")]
    [InlineData("vo-value-field-keys")]
    public void Builder_returns_the_diagnostics_without_throwing(string fixture)
    {
        var build = MetamodelBuilder.Build(Fixture(fixture));
        Assert.Null(build.Model);
        Assert.Contains(build.Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void A_qualified_value_object_of_another_feature_loads_and_builds()
    {
        var build = MetamodelBuilder.Build(Fixture("vo-other-feature-qualified"));
        Assert.DoesNotContain(build.Diagnostics, d => d.Severity == Severity.Error);
        var shipTo = build.Model!.FindEntity("Sales.Order")!.Field("shipTo")!;
        Assert.Equal("Customers.Address", shipTo.ValueObject);
        Assert.Equal(["line1", "line2", "city", "postalCode", "country"], shipTo.Parts.Select(p => p.Name));
    }

    [Fact]
    public void Customers_valid_still_loads_clean()
    {
        var load = ModelLoader.Load(Fixture("customers-valid"));
        Assert.Empty(load.Diagnostics);
    }

    [Fact]
    public void Unqualified_name_from_another_feature_says_how_to_qualify()
    {
        var d = Assert.Single(ModelLoader.Load(Fixture("vo-unknown-other-feature-unqualified")).Diagnostics);
        Assert.Contains("write 'Customers.Address'", d.Message);
    }
}
