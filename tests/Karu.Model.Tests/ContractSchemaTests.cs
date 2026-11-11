using Karu.Metamodel;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>The contract, computed-field and rules keywords (add-extension-sdk group 1): schema errors on ext-schema-*
/// fixtures, and the metamodel built from ext-valid. The contract rules themselves are group 3's.</summary>
public class ContractSchemaTests
{
    const string AppFile = "features/catalogue/catalogue.app.yaml";

    static string Fixture(string name) => Path.Combine(TestPaths.Fixtures, name);

    static AppModel BuildValid()
    {
        var build = MetamodelBuilder.Build(Fixture("ext-valid"));
        Assert.Empty(build.Diagnostics);
        return build.Model!;
    }

    [Fact]
    public void Valid_contracts_fixture_loads_with_no_diagnostics() =>
        Assert.Empty(ModelLoader.Load(Fixture("ext-valid")).Diagnostics);

    [Fact]
    public void Unknown_kind_is_a_schema_error_at_the_value_listing_the_six_kinds()
    {
        var d = Assert.Single(ModelLoader.Load(Fixture("ext-schema-kind-handler")).Diagnostics);
        Assert.Equal((Severity.Error, AppFile, 8, 22, Codes.NotAllowedValue), (d.Severity, d.File, d.Line, d.Col, d.Code));
        Assert.StartsWith("'handler' is not allowed as", d.Message);
        Assert.Contains(" in contract '", d.Message);
        Assert.EndsWith("Use one of: calculation, rule, commandHandler, eventHandler, approverResolver, rowFilter", d.Message);
    }

    [Fact]
    public void Unknown_output_is_a_schema_error_listing_the_six_output_types()
    {
        var d = Assert.Single(ModelLoader.Load(Fixture("ext-schema-output-enum")).Diagnostics);
        Assert.Equal((Severity.Error, AppFile, 8, 59, Codes.NotAllowedValue), (d.Severity, d.File, d.Line, d.Col, d.Code));
        Assert.StartsWith("'money' is not allowed as", d.Message);
        Assert.EndsWith("Use one of: string, int, decimal, bool, date, datetime", d.Message);
    }

    [Fact]
    public void Contracts_load()
    {
        var model = BuildValid();
        var feature = Assert.Single(model.Features);
        Assert.Equal(["Catalogue.IsPremium", "Catalogue.PremiumNeedsWarranty", "Catalogue.ProductLabel", "Catalogue.ProductIsComplete"],
            feature.Contracts.Select(c => c.QualifiedName));
        Assert.Equal(feature.Contracts, model.Contracts);

        var isPremium = model.FindContract("Catalogue.IsPremium")!;
        Assert.Same(feature.Contracts[0], isPremium);
        Assert.Equal(("IsPremium", "catalogue", ContractKind.Calculation, "Catalogue.Product", (FieldType?)FieldType.Bool),
            (isPremium.Name, isPremium.Feature, isPremium.Kind, isPremium.Input, isPremium.Output));
        Assert.Empty(isPremium.Reads);

        var warranty = model.FindContract("Catalogue.PremiumNeedsWarranty")!;
        Assert.Equal((ContractKind.Rule, "Catalogue.Product", (FieldType?)null), (warranty.Kind, warranty.Input, warranty.Output));
        Assert.Equal(FieldType.String, model.FindContract("Catalogue.ProductLabel")!.Output);
        Assert.Null(model.FindContract("IsPremium"));
        Assert.Null(model.FindContract("Catalogue.Missing"));
    }

    [Fact]
    public void Stored_computed_field_loads()
    {
        var premium = BuildValid().FindEntity("Catalogue.Product")!.Field("premium")!;
        Assert.Equal(("Catalogue.IsPremium", true, true, true, false, true),
            (premium.Computed, premium.IsComputed, premium.Stored, premium.ReadOnly, premium.Required, premium.HasColumn));
        Assert.Equal(FieldType.Bool, premium.Type);
    }

    [Fact]
    public void Field_that_is_not_stored_is_computed_and_has_no_column()
    {
        var product = BuildValid().FindEntity("Catalogue.Product")!;
        var label = product.Field("label")!;
        Assert.Equal(("Catalogue.ProductLabel", true, false, true, false),
            (label.Computed, label.IsComputed, label.Stored, label.ReadOnly, label.HasColumn));
        Assert.Equal(["label", "sku", "name", "price", "warrantyMonths", "premium", "decidedAt"], product.DeclaredFields.Select(f => f.Name));
        Assert.Equal(["id", "deletedAt", "sku", "name", "price", "warrantyMonths", "premium", "decidedAt"], product.Columns.Select(f => f.Name));
        Assert.Equal("name", product.DisplayField.Name);
        var sku = product.Field("sku")!;
        Assert.Equal((null, false, false, true), (sku.Computed, sku.IsComputed, sku.Stored, sku.HasColumn));
    }

    [Fact]
    public void Entity_rules_load()
    {
        var model = BuildValid();
        Assert.Equal(["Catalogue.PremiumNeedsWarranty"], model.FindEntity("Catalogue.Product")!.Rules);
    }

    [Fact]
    public void Rules_accepted_on_a_command()
    {
        var command = BuildValid().FindCommand("catalogue", "DecideProduct")!;
        Assert.Equal(["Catalogue.ProductIsComplete"], command.Rules);
        Assert.Equal("Catalogue.Product", command.Entity);
    }

    [Fact]
    public void A_model_without_contracts_has_none()
    {
        var build = MetamodelBuilder.Build(Fixture("valid"));
        Assert.All(build.Model!.Features, f => Assert.Empty(f.Contracts));
        Assert.All(build.Model.Entities, e => Assert.Empty(e.Rules));
        Assert.All(build.Model.Entities.SelectMany(e => e.Fields), f => Assert.False(f.IsComputed));
    }

    // Input the contract rules (group 3) refuse: the builder must throw "Unvalidated ..." and never build a partial or
    // obscurely broken model. The loader's diagnostics are cleared so this holds with and without those rules.
    [Theory]
    [InlineData("IsPremium:            { kind: calculation, input: Product, output: bool }", "IsPremium: { kind: calculation, input: Product }")]
    [InlineData("PremiumNeedsWarranty: { kind: rule, input: Product }", "PremiumNeedsWarranty: { kind: rule, input: Product, output: bool }")]
    [InlineData("PremiumNeedsWarranty: { kind: rule, input: Product }", "PremiumNeedsWarranty: { kind: rule, input: Prodct }")]
    [InlineData("ProductIsComplete:    { kind: rule, input: Product }", "ProductIsComplete: { kind: rule, input: Product, reads: [Missing] }")]
    [InlineData("computed: IsPremium, stored: true", "computed: IsPremum, stored: true")]
    [InlineData("computed: IsPremium, stored: true", "computed: PremiumNeedsWarranty, stored: true")]
    [InlineData("{ type: string, computed: ProductLabel }", "{ type: bool, computed: ProductLabel }")]
    [InlineData("{ type: string, computed: ProductLabel }", "{ type: string, computed: ProductLabel, required: true }")]
    [InlineData("decidedAt:      { type: datetime }", "decidedAt:      { type: datetime, stored: true }")]
    [InlineData("rules: [PremiumNeedsWarranty]", "rules: [IsPremium]")]
    [InlineData("rules: [ProductIsComplete]", "rules: [ProductIsCompleted]")]
    public void Unvalidated_contract_input_throws(string from, string to)
    {
        var dir = Path.Combine(Path.GetTempPath(), "karu-ext-unvalidated-" + Guid.NewGuid().ToString("N"));
        try
        {
            Copy(Fixture("ext-valid"), dir);
            var app = Path.Combine(dir, AppFile);
            var text = File.ReadAllText(app);
            Assert.Contains(from, text);
            File.WriteAllText(app, text.Replace(from, to));
            var loaded = ModelLoader.Load(dir);
            loaded.Diagnostics.Clear();
            var e = Assert.Throws<InvalidOperationException>(() => MetamodelBuilder.Build(loaded));
            Assert.StartsWith("Unvalidated", e.Message);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }

    static void Copy(string from, string to)
    {
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }
}
