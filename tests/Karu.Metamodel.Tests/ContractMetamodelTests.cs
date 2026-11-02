using Karu.Metamodel;

namespace Karu.Metamodel.Tests;

/// <summary>Contracts, computed fields and rules on code-built defs (add-extension-sdk design D3).</summary>
public class ContractMetamodelTests
{
    static FieldDef Field(string name, FieldType type, bool required = false, string? computed = null, bool stored = false,
        bool readOnly = false) =>
        new(name, type, Naming.Column(name), Label.ForField("catalogue", "Product", name),
            required: required, readOnly: readOnly, computed: computed, stored: stored);

    static ContractDef Calculation(string name, FieldType? output) =>
        new(name, "catalogue", ContractKind.Calculation, "Catalogue.Product", output, []);

    [Fact]
    public void Stored_without_computed_throws()
    {
        var e = Assert.Throws<ArgumentException>(() => Field("premium", FieldType.Bool, stored: true));
        Assert.Contains("stored needs computed", e.Message);
    }

    [Fact]
    public void Computed_field_with_required_throws()
    {
        var e = Assert.Throws<ArgumentException>(() => Field("premium", FieldType.Bool, required: true, computed: "Catalogue.IsPremium"));
        Assert.Contains("computed and cannot be required", e.Message);
    }

    [Fact]
    public void Computed_contract_must_be_qualified() =>
        Assert.Throws<ArgumentException>(() => Field("premium", FieldType.Bool, computed: "IsPremium"));

    [Fact]
    public void A_field_that_is_not_computed_has_a_column()
    {
        var f = Field("sku", FieldType.String);
        Assert.Equal((null, false, false, true), (f.Computed, f.IsComputed, f.Stored, f.HasColumn));
        Assert.True(FieldDef.PlatformId.HasColumn);
        Assert.True(FieldDef.PlatformDeletedAt.HasColumn);
    }

    [Fact]
    public void HasColumn_and_Columns_leave_out_the_field_that_is_not_stored()
    {
        var label = Field("label", FieldType.String, computed: "Catalogue.ProductLabel", readOnly: true);
        var premium = Field("premium", FieldType.Bool, computed: "Catalogue.IsPremium", stored: true, readOnly: true);
        Assert.Equal((true, false, false), (label.IsComputed, label.Stored, label.HasColumn));
        Assert.Equal((true, true, true), (premium.IsComputed, premium.Stored, premium.HasColumn));

        var e = new EntityDef("catalogue", "Product", [label, Field("sku", FieldType.String), premium]);
        Assert.Equal(["id", "deletedAt", "label", "sku", "premium"], e.Fields.Select(f => f.Name));
        Assert.Equal(["id", "deletedAt", "sku", "premium"], e.Columns.Select(f => f.Name));
    }

    [Fact]
    public void Display_field_skips_a_field_that_is_not_stored()
    {
        var label = Field("label", FieldType.String, computed: "Catalogue.ProductLabel", readOnly: true);
        var e = new EntityDef("catalogue", "Product", [label, Field("sku", FieldType.String)]);
        Assert.Equal("sku", e.DisplayField.Name);

        var named = new EntityDef("catalogue", "Product", [Field("name", FieldType.String, computed: "Catalogue.ProductLabel"), label]);
        Assert.Same(named.Id, named.DisplayField);

        var stored = Field("code", FieldType.String, computed: "Catalogue.ProductCode", stored: true);
        Assert.Equal("code", new EntityDef("catalogue", "Product", [label, stored]).DisplayField.Name);
    }

    [Fact]
    public void Calculation_without_output_throws()
    {
        var e = Assert.Throws<ArgumentException>(() => Calculation("IsPremium", null));
        Assert.Contains("needs an output", e.Message);
    }

    [Fact]
    public void Rule_with_output_throws() =>
        Assert.Throws<ArgumentException>(() => new ContractDef("Check", "catalogue", ContractKind.Rule, "Catalogue.Product", FieldType.Bool, []));

    [Theory]
    [InlineData(FieldType.Id)]
    [InlineData(FieldType.Ref)]
    [InlineData(FieldType.Enum)]
    public void Calculation_output_that_is_not_a_value_type_throws(FieldType output) =>
        Assert.Throws<ArgumentException>(() => Calculation("IsPremium", output));

    [Fact]
    public void Contract_names_must_be_qualified()
    {
        Assert.Throws<ArgumentException>(() => new ContractDef("Check", "catalogue", ContractKind.Rule, "Product", null, []));
        Assert.Throws<ArgumentException>(() => new ContractDef("Check", "catalogue", ContractKind.Rule, "Catalogue.Product", null, ["Brand"]));
    }

    [Fact]
    public void Contract_shape()
    {
        var c = new ContractDef("IsPremium", "catalogue", ContractKind.Calculation, "Catalogue.Product", FieldType.Bool,
            ["Inventory.StockItem", "Catalogue.Brand"]);
        Assert.Equal(("Catalogue.IsPremium", ContractKind.Calculation, "Catalogue.Product", (FieldType?)FieldType.Bool),
            (c.QualifiedName, c.Kind, c.Input, c.Output));
        Assert.Equal(["Inventory.StockItem", "Catalogue.Brand"], c.Reads);
        var rule = new ContractDef("PremiumNeedsWarranty", "catalogue", ContractKind.Rule, "Catalogue.Product", null, []);
        Assert.Null(rule.Output);
    }

    [Fact]
    public void Rules_default_to_empty_and_keep_declaration_order()
    {
        var e = new EntityDef("catalogue", "Product", [Field("sku", FieldType.String)]);
        Assert.Empty(e.Rules);
        e = e with { Rules = ["Catalogue.B", "Catalogue.A"] };
        Assert.Equal(["Catalogue.B", "Catalogue.A"], e.Rules);
        Assert.Throws<ArgumentException>(() => e with { Rules = ["A"] });

        var cmd = new CommandDef("Decide", "catalogue", "Catalogue.Product", CommandKind.Custom, null, null, [],
            [new SetDef("sku", SetToken.Now)], []);
        Assert.Empty(cmd.Rules);
        Assert.Equal(["Catalogue.ProductIsComplete"], (cmd with { Rules = ["Catalogue.ProductIsComplete"] }).Rules);
        Assert.Throws<ArgumentException>(() => cmd with { Rules = ["ProductIsComplete"] });
    }

    [Fact]
    public void Delete_command_takes_no_rules()
    {
        var delete = new CommandDef("DeleteProduct", "catalogue", "Catalogue.Product", CommandKind.Delete, null, null, [], [], []);
        Assert.Throws<ArgumentException>(() => delete with { Rules = ["Catalogue.PremiumNeedsWarranty"] });
        Assert.Empty((delete with { Rules = [] }).Rules);
    }

    [Fact]
    public void Feature_and_model_contracts()
    {
        var product = new EntityDef("catalogue", "Product", [Field("sku", FieldType.String)]);
        var isPremium = Calculation("IsPremium", FieldType.Bool);
        var rule = new ContractDef("PremiumNeedsWarranty", "catalogue", ContractKind.Rule, "Catalogue.Product", null, []);
        var feature = new FeatureDef("catalogue", "Catalogue", [product]) { Contracts = [isPremium, rule] };
        Assert.Empty(new FeatureDef("orders", "Orders", []).Contracts);

        var model = new AppModel("shop", "Shop", [feature, new FeatureDef("orders", "Orders", [])],
            new DataSourceDef("default", "sqlite", "data/app.db", null));
        Assert.Equal([isPremium, rule], model.Contracts);
        Assert.Same(rule, model.FindContract("Catalogue.PremiumNeedsWarranty"));
        Assert.Null(model.FindContract("PremiumNeedsWarranty"));
        Assert.Null(model.FindContract("Orders.PremiumNeedsWarranty"));
    }
}
