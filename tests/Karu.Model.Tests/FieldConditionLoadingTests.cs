using Karu.Metamodel;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>Builds field conditions, the entity row filter and the rowFilter contract from YAML
/// (add-conditions-audit-row-filter design D3). The load rules for invalid input are group 4's; these tests pin what
/// the builder does meanwhile: it builds what it can and does not throw.</summary>
public class FieldConditionLoadingTests
{
    static AppModel Build(string fixture)
    {
        var build = MetamodelBuilder.Build(Path.Combine(TestPaths.Fixtures, fixture));
        Assert.DoesNotContain(build.Diagnostics, d => d.Severity == Severity.Error);
        return build.Model!;
    }

    /// <summary>The row-filter-valid fixture with the catalogue feature file replaced.</summary>
    sealed class Temp : IDisposable
    {
        readonly string _dir = Path.Combine(Path.GetTempPath(), "karu-fcl-" + Guid.NewGuid().ToString("N"));
        public Temp(string catalogueYaml)
        {
            CopyDirectory(Path.Combine(TestPaths.Fixtures, "row-filter-valid"), _dir);
            File.WriteAllText(Path.Combine(_dir, "features", "catalogue", "catalogue.app.yaml"), catalogueYaml);
        }
        public BuildResult Build() => MetamodelBuilder.Build(_dir);
        /// <summary>The load rules (group 4) report these models, so the builder is never reached through
        /// <see cref="MetamodelBuilder.Build(string, IReadOnlyList{DialectLimits}?)"/>; this drops the errors (after asserting
        /// there are some) to keep pinning that the builder itself does not throw on them.</summary>
        public BuildResult BuildAnyway()
        {
            var loaded = ModelLoader.Load(_dir);
            Assert.Contains(loaded.Diagnostics, d => d.Severity == Severity.Error);
            loaded.Diagnostics.RemoveAll(d => d.Severity == Severity.Error);
            return MetamodelBuilder.Build(loaded);
        }
        public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }
        static void CopyDirectory(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
            foreach (var d in Directory.GetDirectories(from)) CopyDirectory(d, Path.Combine(to, Path.GetFileName(d)));
        }
    }

    [Fact]
    public void Tax_number_for_business_customers_holds_segment_eq_Business()
    {
        var customer = Build("field-conditions-valid").FindEntity("Customers.Customer")!;
        var tax = customer.Field("taxNumber")!;
        Assert.Equal(new CondCompare("segment", CondOp.Eq, "Business"), tax.RequiredWhen);
        Assert.Null(tax.ReadonlyWhen);
        Assert.False(tax.Required);
        Assert.Equal("all(segment Eq Business,not(name IsNull ))", Show(customer.Field("vatId")!.RequiredWhen));
        Assert.Null(customer.Field("name")!.RequiredWhen);
        Assert.Null(customer.ReadonlyWhen);
        Assert.Null(customer.RowFilter);
        // The rebuilt entity keeps its shape.
        Assert.Equal(["id", "deletedAt", "name", "segment", "taxNumber", "vatId"], customer.Fields.Select(f => f.Name));
    }

    [Fact]
    public void Price_of_active_products_holds_status_eq_Active_and_reference_paths_are_kept()
    {
        var product = Build("field-conditions-valid").FindEntity("Catalogue.Product")!;
        var price = product.Field("price")!;
        Assert.Equal(new CondCompare("status", CondOp.Eq, "Active"), price.ReadonlyWhen);
        Assert.Null(price.RequiredWhen);
        Assert.True(price.Required);
        Assert.Equal(new CondCompare("brand.name", CondOp.Eq, "Lumina"), product.Field("note")!.ReadonlyWhen);
        Assert.Null(product.Field("name")!.ReadonlyWhen);
        Assert.Equal(["brand_id", "status", "price"], product.Columns.Select(c => c.Column).Skip(3).Take(3));
    }

    [Fact]
    public void Products_for_the_callers_role_is_the_row_filter_of_Product_without_extensions()
    {
        var model = Build("row-filter-valid");
        var product = model.FindEntity("Catalogue.Product")!;
        Assert.Equal("Catalogue.ProductsForRole", product.RowFilter);
        var contract = model.FindContract("Catalogue.ProductsForRole")!;
        Assert.Equal(ContractKind.RowFilter, contract.Kind);
        Assert.Equal("Catalogue.Product", contract.FilteredEntity);
        Assert.False(contract.HasInput);
        Assert.Null(contract.Output);
        Assert.Null(contract.Event);
        Assert.Empty(contract.Reads);
    }

    [Fact]
    public void A_model_without_the_new_keywords_has_none_of_them()
    {
        var model = Build("ext-valid");
        Assert.All(model.Entities, e =>
        {
            Assert.Null(e.RowFilter);
            Assert.All(e.Fields, f => { Assert.Null(f.RequiredWhen); Assert.Null(f.ReadonlyWhen); });
        });
    }

    // ---- invalid input: group 4's load rules report it; the builder, reached with the errors dropped, must not throw ----

    [Fact]
    public void An_unknown_path_in_a_field_condition_leaves_it_null_instead_of_throwing()
    {
        using var t = new Temp("""
            entities:
              Product:
                fields:
                  name: { type: string, requiredWhen: { nope: x }, readonlyWhen: { name: y } }
            """);
        var name = t.BuildAnyway().Model!.FindEntity("Catalogue.Product")!.Field("name")!;
        Assert.Null(name.RequiredWhen);
        Assert.Equal(new CondCompare("name", CondOp.Eq, "y"), name.ReadonlyWhen);
    }

    [Fact]
    public void A_requiredWhen_through_a_reference_is_built_as_written()
    {
        using var t = new Temp("""
            entities:
              Brand:
                fields:
                  name: { type: string }
              Product:
                fields:
                  brand: { ref: Brand }
                  note:  { type: string, requiredWhen: { brand.name: Lumina } }
            """);
        Assert.Equal(new CondCompare("brand.name", CondOp.Eq, "Lumina"),
            t.BuildAnyway().Model!.FindEntity("Catalogue.Product")!.Field("note")!.RequiredWhen);
    }

    [Fact]
    public void A_row_filter_naming_no_contract_is_kept_as_a_qualified_name()
    {
        using var t = new Temp("""
            entities:
              Product:
                fields:
                  name: { type: string }
                rowFilter: Missing
            """);
        var model = t.BuildAnyway().Model!;
        Assert.Equal("Catalogue.Missing", model.FindEntity("Catalogue.Product")!.RowFilter);
        Assert.Null(model.FindContract("Catalogue.Missing"));
    }

    [Theory]
    [InlineData("{ kind: rowFilter, entity: Product, input: Product }", true)]
    [InlineData("{ kind: rowFilter, entity: Product, output: bool }", true)]
    [InlineData("{ kind: rowFilter, input: Product }", false)]
    [InlineData("{ kind: rowFilter }", false)]
    public void An_invalid_row_filter_contract_does_not_throw(string contract, bool built)
    {
        using var t = new Temp($$"""
            entities:
              Product:
                fields:
                  name: { type: string }
                rowFilter: F
            contracts:
              F: {{contract}}
            """);
        var f = t.BuildAnyway().Model!.FindContract("Catalogue.F");
        if (built)
        {
            Assert.Equal(ContractKind.RowFilter, f!.Kind);
            Assert.Equal("Catalogue.Product", f.FilteredEntity);
            Assert.Null(f.Output);
        }
        else Assert.Null(f);
    }

    static string Show(ConditionDef? c) => c switch
    {
        null => "null",
        CondAll a => "all(" + string.Join(",", a.Items.Select(Show)) + ")",
        CondAny a => "any(" + string.Join(",", a.Items.Select(Show)) + ")",
        CondNot n => "not(" + Show(n.Inner) + ")",
        CondCompare cmp => $"{cmp.Path} {cmp.Op} {cmp.Value}",
        _ => c.ToString()!,
    };
}
