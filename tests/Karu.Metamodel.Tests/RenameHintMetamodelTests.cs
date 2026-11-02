using Karu.Metamodel;

namespace Karu.Metamodel.Tests;

/// <summary>FieldDef.RenamedFrom (add-alter-migrations group 1): the optional last constructor parameter.</summary>
public class RenameHintMetamodelTests
{
    [Fact]
    public void RenamedFrom_defaults_to_null()
    {
        var f = new FieldDef("warrantyPeriod", FieldType.Int, "warranty_period", new Label("a", "A"));
        Assert.Null(f.RenamedFrom);
        Assert.Null(FieldDef.PlatformId.RenamedFrom);
        Assert.Null(FieldDef.PlatformDeletedAt.RenamedFrom);
    }

    [Fact]
    public void Typed_field_keeps_its_hint()
    {
        var f = new FieldDef("warrantyPeriod", FieldType.Int, "warranty_period", new Label("a", "A"),
            required: true, renamedFrom: "warrantyMonths");
        Assert.Equal("warrantyMonths", f.RenamedFrom);
    }

    [Fact]
    public void Reference_field_keeps_its_hint()
    {
        var f = new FieldDef("maker", FieldType.Ref, Naming.ReferenceColumn("maker"), new Label("a", "A"),
            target: new ReferenceTarget("Catalogue.Brand", "catalogue_brand"), renamedFrom: "brand");
        Assert.Equal("brand", f.RenamedFrom);
        Assert.Equal("maker_id", f.Column);
    }
}
