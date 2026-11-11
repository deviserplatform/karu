using Karu.Metamodel;

namespace Karu.Metamodel.Tests;

/// <summary>Field conditions, the entity row filter and the rowFilter contract kind in the metamodel
/// (add-conditions-audit-row-filter design D3).</summary>
public class FieldConditionMetamodelTests
{
    static FieldDef Str(string name, ConditionDef? requiredWhen = null, ConditionDef? readonlyWhen = null) =>
        new FieldDef(name, FieldType.String, Naming.Column(name), Label.ForField("catalogue", "Product", name))
        { RequiredWhen = requiredWhen, ReadonlyWhen = readonlyWhen };

    static readonly ConditionDef Business = new CondCompare("segment", CondOp.Eq, "Business");

    [Fact]
    public void Fields_carry_required_when_and_readonly_when_and_default_to_null()
    {
        var plain = Str("name");
        Assert.Null(plain.RequiredWhen);
        Assert.Null(plain.ReadonlyWhen);
        var f = Str("taxNumber", requiredWhen: Business, readonlyWhen: new CondCompare("status", CondOp.Eq, "Active"));
        Assert.Equal(Business, f.RequiredWhen);
        Assert.Equal(new CondCompare("status", CondOp.Eq, "Active"), f.ReadonlyWhen);
        var entity = new EntityDef("catalogue", "Product", [plain, f]);
        Assert.Equal(Business, entity.Field("taxNumber")!.RequiredWhen);
        Assert.Null(entity.Field("name")!.RequiredWhen);
    }

    [Fact]
    public void Entity_row_filter_is_a_qualified_contract_name_or_null()
    {
        Assert.Null(new EntityDef("catalogue", "Product", [Str("name")]).RowFilter);
        var e = new EntityDef("catalogue", "Product", [Str("name")]) { RowFilter = "Catalogue.ProductsForRole" };
        Assert.Equal("Catalogue.ProductsForRole", e.RowFilter);
        var ex = Assert.Throws<ArgumentException>(() => new EntityDef("catalogue", "Product", [Str("name")]) { RowFilter = "ProductsForRole" });
        Assert.Contains("qualified", ex.Message);
    }

    [Fact]
    public void Row_filter_contract_names_the_filtered_entity_and_has_no_record_input_or_output()
    {
        var c = new ContractDef("ProductsForRole", "catalogue", ContractKind.RowFilter, "Catalogue.Product", null, []);
        Assert.Equal(ContractKind.RowFilter, c.Kind);
        Assert.Equal("Catalogue.Product", c.FilteredEntity);
        Assert.Equal("Catalogue.Product", c.Input);
        Assert.False(c.HasInput);
        Assert.Null(c.Output);
        Assert.Null(c.Event);
        Assert.Equal("Catalogue.ProductsForRole", c.QualifiedName);
    }

    [Fact]
    public void Row_filters_refuse_missing_entity_output_and_event()
    {
        Assert.Throws<ArgumentException>(() => new ContractDef("F", "catalogue", ContractKind.RowFilter, "", null, []));
        Assert.Throws<ArgumentException>(() => new ContractDef("F", "catalogue", ContractKind.RowFilter, "Product", null, []));
        Assert.Throws<ArgumentException>(() => new ContractDef("F", "catalogue", ContractKind.RowFilter, "Catalogue.Product", FieldType.Bool, []));
        Assert.Throws<ArgumentException>(() => new ContractDef("F", "catalogue", ContractKind.RowFilter, "Catalogue.Product", null, [], "Catalogue.Changed"));
    }

    [Fact]
    public void Existing_kinds_are_unchanged()
    {
        var rule = new ContractDef("R", "catalogue", ContractKind.Rule, "Catalogue.Product", null, []);
        Assert.True(rule.HasInput);
        Assert.Null(rule.FilteredEntity);
        var calc = new ContractDef("C", "catalogue", ContractKind.Calculation, "Catalogue.Product", FieldType.Bool, []);
        Assert.True(calc.HasInput);
        Assert.Null(calc.FilteredEntity);
        Assert.True(new ContractDef("H", "catalogue", ContractKind.CommandHandler, "Catalogue.Product", null, []).HasInput);
        Assert.True(new ContractDef("A", "catalogue", ContractKind.ApproverResolver, "Catalogue.Product", null, []).HasInput);
        var ev = new ContractDef("E", "catalogue", ContractKind.EventHandler, "", null, [], "Catalogue.Changed");
        Assert.False(ev.HasInput);
        Assert.Null(ev.FilteredEntity);
        Assert.Equal(["Calculation", "Rule", "CommandHandler", "EventHandler", "ApproverResolver", "RowFilter"],
            Enum.GetNames<ContractKind>());
    }

    [Fact]
    public void Entities_without_the_new_members_have_none()
    {
        var e = new EntityDef("catalogue", "Product", [Str("name")]);
        Assert.Null(e.RowFilter);
        Assert.All(e.Fields, f => { Assert.Null(f.RequiredWhen); Assert.Null(f.ReadonlyWhen); });
    }

    [Fact]
    public void Layer_boundary_still_holds_for_the_new_members()
    {
        var types = typeof(AppModel).Assembly.GetTypes().Where(t => t.Namespace == "Karu.Metamodel").ToList();
        Assert.Empty(LayerBoundaryTests.Violations(types));
    }
}
