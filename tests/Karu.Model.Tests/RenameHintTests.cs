using Karu.Metamodel;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>The <c>renamedFrom</c> field hint (add-alter-migrations group 1): schema, KARU313 rules and the built
/// metamodel. Exact locations are also pinned by each rename-* fixture's expected.txt; these tests pin codes,
/// positions, wording and the metamodel value.</summary>
public class RenameHintTests
{
    const string AppFile = "features/catalogue/catalogue.app.yaml";

    static string Fixture(string name) => Path.Combine(TestPaths.Fixtures, name);

    static AppModel Build(string fixture)
    {
        var build = MetamodelBuilder.Build(Fixture(fixture));
        Assert.Empty(build.Diagnostics);
        return build.Model!;
    }

    [Fact]
    public void Rename_hint_loads()
    {
        var field = Build("rename-loads").FindEntity("Catalogue.Product")!.Field("warrantyPeriod")!;
        Assert.Equal("warrantyMonths", field.RenamedFrom);
        Assert.Equal((FieldType.Int, true, "warranty_period"), (field.Type, field.Required, field.Column));
    }

    [Fact]
    public void Hint_on_a_reference_field()
    {
        var product = Build("rename-reference").FindEntity("Catalogue.Product")!;
        var maker = product.Field("maker")!;
        Assert.Equal(FieldType.Ref, maker.Type);
        Assert.Equal("brand", maker.RenamedFrom);
        Assert.Null(product.Field("sku")!.RenamedFrom);
    }

    [Fact]
    public void Fields_without_a_hint_have_none()
    {
        var product = Build("valid").FindEntity("Catalogue.Product")!;
        Assert.All(product.Fields, f => Assert.Null(f.RenamedFrom));
    }

    [Theory]
    [InlineData("rename-declared-field", 5, 43,
        "'name' is still declared in Product; 'renamedFrom' names the field's previous name, which no longer exists")]
    [InlineData("rename-self", 4, 41, "a field cannot be renamed from itself; remove 'renamedFrom' from 'sku'")]
    [InlineData("rename-platform", 5, 49,
        "'deletedAt' is a platform field and cannot be renamed; remove 'renamedFrom' from 'removedOn'")]
    [InlineData("rename-duplicate-old-name", 5, 39,
        "field 'a' is already renamed from 'old'; each previous name can be used once")]
    [InlineData("rename-command-input", 11, 31,
        "'renamedFrom' applies to entity fields only; remove it from the input 'reason'")]
    public void Rule_errors_are_KARU313_at_the_hint(string fixture, int line, int col, string message)
    {
        var d = Assert.Single(ModelLoader.Load(Fixture(fixture)).Diagnostics);
        Assert.Equal((Severity.Error, AppFile, line, col, Codes.RenameHint), (d.Severity, d.File, d.Line, d.Col, d.Code));
        Assert.Equal(message, d.Message);
    }

    [Fact]
    public void Rename_hint_code_is_KARU313() => Assert.Equal("KARU313", Codes.RenameHint);

    [Fact]
    public void Hint_not_camelCase_is_a_schema_error_at_the_value()
    {
        var d = Assert.Single(ModelLoader.Load(Fixture("rename-not-camel-case")).Diagnostics);
        Assert.Equal((Severity.Error, AppFile, 4, 43, Codes.BadPattern), (d.Severity, d.File, d.Line, d.Col, d.Code));
        Assert.Contains("'Old_Name'", d.Message);
    }

    [Fact]
    public void Entity_rename_hint_is_an_unknown_key()
    {
        var d = Assert.Single(ModelLoader.Load(Fixture("rename-entity-hint")).Diagnostics);
        Assert.Equal((Severity.Error, AppFile, 3, 5, Codes.UnknownKey), (d.Severity, d.File, d.Line, d.Col, d.Code));
        Assert.StartsWith("unknown key 'renamedFrom'", d.Message);
    }

    [Fact]
    public void An_invalid_hint_fails_the_build_with_diagnostics_and_no_model()
    {
        var build = MetamodelBuilder.Build(Fixture("rename-self"));
        Assert.Null(build.Model);
        Assert.Equal(Codes.RenameHint, Assert.Single(build.Diagnostics).Code);
    }
}
