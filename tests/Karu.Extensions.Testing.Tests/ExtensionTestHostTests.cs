using System.Xml.Linq;
using Karu.Extensions.Sdk;

namespace Karu.Extensions.Testing.Tests;

public class ExtensionTestHostTests
{
    static readonly string RepoRoot = FindRepoRoot();
    static readonly string Fixtures = Path.Combine(RepoRoot, "tests", "Karu.Extensions.Tests", "fixtures");
    static readonly string GoodModel = Path.Combine(Fixtures, "good");
    static readonly string MismatchModel = Path.Combine(Fixtures, "mismatch");

    static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) return dir.FullName;
        throw new InvalidOperationException($"No Karu.slnx above {AppContext.BaseDirectory}");
    }

    static ExtensionTestHost GoodHost() => ExtensionTestHost.Load(GoodModel, typeof(Good.Extensions.IsPremium).Assembly);

    // 7.1 Load and Record

    [Fact]
    public void Record_leaves_unset_fields_null_and_converts_values()
    {
        var host = GoodHost();
        var product = host.Record("Catalogue.Product", new() { ["price"] = 1500m, ["warrantyMonths"] = 6 });
        Assert.Equal("Catalogue.Product", product.Entity);
        Assert.Equal(1500m, product.Get<decimal>("price"));
        Assert.Equal(6, product.Get<int>("warrantyMonths"));
        Assert.True(product.IsNull("sku"));
        Assert.Null(product.Get<bool?>("premium"));
    }

    [Fact]
    public void Record_built_with_a_misspelt_field_fails_with_the_SDK_message()
    {
        var host = GoodHost();
        var e = Assert.Throws<UnknownFieldException>(() => host.Record("Catalogue.Product", new() { ["prise"] = 1000m }));
        var sdk = Assert.Throws<UnknownFieldException>(() =>
            EntityRecord.Create(SchemaMap.Entity(host.Model.FindEntity("Catalogue.Product")!), new Dictionary<string, object?> { ["prise"] = 1000m }));
        Assert.Equal(sdk.Message, e.Message);
        Assert.StartsWith("Entity 'Catalogue.Product' has no field 'prise'. Did you mean 'price'? Known fields: ", e.Message);
    }

    [Fact]
    public void Record_of_an_unknown_entity_suggests_the_closest()
    {
        var e = Assert.Throws<ExtensionTestException>(() => GoodHost().Record("Catalogue.Produkt", new()));
        Assert.Equal("The model has no entity 'Catalogue.Produkt'. Did you mean 'Catalogue.Product'?", e.Message);
    }

    [Fact]
    public void Assembly_does_not_match_the_model()
    {
        var e = Assert.Throws<ExtensionTestException>(() =>
            ExtensionTestHost.Load(MismatchModel, typeof(Mismatch.Extensions.IsPremium).Assembly));
        Assert.Contains("IsPremium returns decimal, but contract 'Catalogue.IsPremium' declares output bool", e.Message);
        Assert.Contains("KARU918", e.Message);
        Assert.Contains(e.Diagnostics, d => d.Code == "KARU918");
        Assert.Contains(e.Diagnostics, d => d.Code == "KARU916");
        Assert.Contains(e.Diagnostics, d => d.Code == "KARU917");
        Assert.Contains(e.Diagnostics, d => d.Code == "KARU920");
        // PremiumNeedsWarranty is declared but not implemented by this assembly: not a problem for the helpers.
        Assert.DoesNotContain(e.Diagnostics, d => d.Code == "KARU915");
        Assert.DoesNotContain("PremiumNeedsWarranty", e.Message);
    }

    [Fact]
    public void Contracts_the_assembly_does_not_implement_are_not_errors()
    {
        // The mismatch model declares HasWarranty and SkuIsUpper too; Good.Extensions implements neither.
        var host = ExtensionTestHost.Load(MismatchModel, typeof(Good.Extensions.IsPremium).Assembly);
        var product = host.Record("Catalogue.Product", new() { ["price"] = 1500m });
        Assert.True(host.Calculate<bool>("Catalogue.IsPremium", product));
        var e = Assert.Throws<ExtensionTestException>(() => host.Calculate<bool>("Catalogue.HasWarranty", product));
        Assert.Equal("Contract 'Catalogue.HasWarranty' is not implemented in Good.Extensions.", e.Message);
    }

    [Fact]
    public void An_assembly_without_extensions_loads()
    {
        var host = ExtensionTestHost.Load(GoodModel, typeof(EntityRecord).Assembly);
        Assert.Equal(Path.GetFullPath(GoodModel), host.ModelRoot);
    }

    [Fact]
    public void A_model_with_errors_throws_with_its_diagnostics()
    {
        var folder = Path.Combine(Path.GetTempPath(), "karu-testing-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var e = Assert.Throws<ExtensionTestException>(() =>
                ExtensionTestHost.Load(folder, typeof(Good.Extensions.IsPremium).Assembly));
            var d = Assert.Single(e.Diagnostics);
            Assert.Equal("app.yaml", d.File);
            Assert.Contains(d.ToString(), e.Message);
            Assert.Contains("the model folder has no app.yaml manifest", e.Message);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    // 7.2 Calculate and Check

    [Fact]
    public void Unit_test_of_a_calculation()
    {
        var host = GoodHost();
        Assert.True(host.Calculate<bool>("Catalogue.IsPremium", host.Record("Catalogue.Product", new() { ["price"] = 1000.00m })));
        Assert.False(host.Calculate<bool>("Catalogue.IsPremium", host.Record("Catalogue.Product", new() { ["price"] = 999.99m })));
        Assert.Equal(true, host.Calculate<bool?>("Catalogue.IsPremium", host.Record("Catalogue.Product", new() { ["price"] = 1000m })));
    }

    [Fact]
    public void Unit_test_of_a_rule()
    {
        var host = GoodHost();
        var outcome = host.Check("Catalogue.PremiumNeedsWarranty",
            host.Record("Catalogue.Product", new() { ["price"] = 1500.00m, ["warrantyMonths"] = 6 }));
        Assert.False(outcome.Valid);
        var error = Assert.Single(outcome.Errors);
        Assert.Equal("warrantyMonths", error.Field);
        Assert.Equal("Premium products need at least 12 warranty months.", error.Message);

        var ok = host.Check("Catalogue.PremiumNeedsWarranty",
            host.Record("Catalogue.Product", new() { ["price"] = 1500.00m, ["warrantyMonths"] = 12, ["premium"] = true }));
        Assert.True(ok.Valid);
        Assert.Empty(ok.Errors);
    }

    [Fact]
    public void An_extension_exception_surfaces_with_the_failure_text()
    {
        var host = GoodHost();
        // price is unset, so Get<decimal>("price") throws inside the extension.
        var e = Assert.Throws<ExtensionTestException>(() =>
            host.Calculate<bool>("Catalogue.IsPremium", host.Record("Catalogue.Product", new())));
        Assert.Equal("Contract 'Catalogue.IsPremium' failed: Catalogue.Product.price is null; read it as Decimal? instead.", e.Message);
        Assert.Empty(e.Diagnostics);
    }

    [Fact]
    public void A_calculation_rejects_a_computed_value_as_at_runtime()
    {
        var host = GoodHost();
        var e = Assert.Throws<ExtensionTestException>(() => host.Calculate<bool>("Catalogue.IsPremium",
            host.Record("Catalogue.Product", new() { ["price"] = 1500m, ["premium"] = true })));
        Assert.StartsWith("Contract 'Catalogue.IsPremium' failed: ", e.Message);
        Assert.Contains("premium", e.Message);
    }

    [Fact]
    public void Misused_contracts_throw()
    {
        var host = GoodHost();
        var product = host.Record("Catalogue.Product", new() { ["price"] = 1500m, ["warrantyMonths"] = 12 });
        Assert.Equal("Contract 'Catalogue.IsPremium' returns bool; calculate it as Boolean, not as Decimal.",
            Assert.Throws<ExtensionTestException>(() => host.Calculate<decimal>("Catalogue.IsPremium", product)).Message);
        Assert.Equal("Contract 'Catalogue.PremiumNeedsWarranty' is a rule; use Check, not Calculate.",
            Assert.Throws<ExtensionTestException>(() => host.Calculate<bool>("Catalogue.PremiumNeedsWarranty", product)).Message);
        Assert.Equal("Contract 'Catalogue.IsPremium' is a calculation; use Calculate, not Check.",
            Assert.Throws<ExtensionTestException>(() => host.Check("Catalogue.IsPremium", product)).Message);
        Assert.Equal("The model declares no contract 'Catalogue.IsPremum'. Did you mean 'Catalogue.IsPremium'?",
            Assert.Throws<ExtensionTestException>(() => host.Check("Catalogue.IsPremum", product)).Message);
        var brand = host.Record("Catalogue.Brand", new() { ["name"] = "Acme" });
        Assert.Equal("Contract 'Catalogue.IsPremium' takes a Catalogue.Product record, not a Catalogue.Brand record.",
            Assert.Throws<ExtensionTestException>(() => host.Calculate<bool>("Catalogue.IsPremium", brand)).Message);
    }

    [Fact]
    public void The_helpers_reference_no_test_framework()
    {
        var project = XDocument.Load(Path.Combine(RepoRoot, "src", "Karu.Extensions.Testing", "Karu.Extensions.Testing.csproj"));
        Assert.Empty(project.Descendants("PackageReference"));
        var references = project.Descendants("ProjectReference").Select(r => (string)r.Attribute("Include")!).ToArray();
        Assert.Equal([@"..\Karu.Model\Karu.Model.csproj"], references);
        var assemblies = typeof(ExtensionTestHost).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToArray();
        Assert.DoesNotContain(assemblies, a => a.StartsWith("xunit", StringComparison.OrdinalIgnoreCase)
            || a.StartsWith("nunit", StringComparison.OrdinalIgnoreCase) || a.Contains("VisualStudio.TestPlatform", StringComparison.Ordinal));
    }
}
