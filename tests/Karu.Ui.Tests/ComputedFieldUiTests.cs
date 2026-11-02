using Karu.Metamodel;
using Karu.Metamodel.Ui;
using Karu.Ui;

namespace Karu.Ui.Tests;

/// <summary>
/// add-extension-sdk task 9.3 (ui-metadata "Computed fields read-only in metadata", "Form page content", "List page
/// content"; design D10) on a code-built catalogue: Product with the stored calculation <c>premium</c> and the
/// calculation <c>label</c> that is not stored.
/// </summary>
public class ComputedFieldUiTests
{
    private const string C = Pilot.C;

    /// <summary>A computed field as MetamodelBuilder builds it: read-only, not required.</summary>
    private static FieldDef Computed(string name, FieldType type, string contract, bool stored) =>
        new(name, type, Naming.Column(name), Label.ForField(C, "Product", name), readOnly: true,
            computed: $"Catalogue.{contract}", stored: stored);

    private static AppModel Model()
    {
        var product = new EntityDef(C, "Product",
        [
            Pilot.F(C, "Product", "sku", FieldType.String, req: true, max: 32),
            Pilot.F(C, "Product", "name", FieldType.String, req: true, max: 200),
            Pilot.F(C, "Product", "price", FieldType.Decimal, req: true, min: 0m),
            Pilot.F(C, "Product", "status", FieldType.Enum, req: true, values: ["Draft", "Active"], readOnly: true, defaultValue: "Draft"),
            Computed("premium", FieldType.Bool, "IsPremium", stored: true),
            Computed("label", FieldType.String, "ProductLabel", stored: false),
        ])
        {
            StateMachines = [new StateMachineDef("status", [new StateMoves("Draft", ["Active"])])],
        };
        var contracts = new[]
        {
            new ContractDef("IsPremium", C, ContractKind.Calculation, "Catalogue.Product", FieldType.Bool, []),
            new ContractDef("ProductLabel", C, ContractKind.Calculation, "Catalogue.Product", FieldType.String, []),
        };
        // A code-built query and filters that KARU907 would refuse in YAML: label is offered as a user filter.
        var all = new QueryDef("AllProducts", C, "Catalogue.Product", ["sku", "name", "premium"], null, [new OrderDef("name")]);
        var feature = new FeatureDef(C, "Catalogue", [product], [all]) { Contracts = contracts };
        return new AppModel("backoffice", "Backoffice", [feature], new DataSourceDef("main", "sqlite", "backoffice.db"));
    }

    private static UiOverrides Ui(bool sections = true)
    {
        var pages = new List<PageDef>
        {
            new("ProductsByName", C, PageTemplate.List,
                new GridDef("Catalogue.AllProducts", ["sku", "name", "premium"], ["sku", "label", "premium"]), null),
        };
        if (sections)
            pages.Add(new("ProductDetail", C, PageTemplate.Detail, null, new FormDef("Catalogue.Product",
            [
                new SectionDef("Identity", ["sku", "name"]),
                new SectionDef("Pricing", ["price"]),
            ])));
        return new UiOverrides([new FeatureUi(C, pages, null)]);
    }

    private static UiMetadata Metadata(bool sections = true) => EffectiveUi.Compute(Model(), Ui(sections));

    [Fact]
    public void Premium_read_only_on_the_detail_page()
    {
        var detail = Pilot.JsonPage(Metadata(), "ProductDetail");
        var fields = detail["fields"]!.AsArray().ToDictionary(f => (string)f!["field"]!, f => f!.AsObject());
        Assert.Equal("bool", (string?)fields["premium"]["type"]);
        Assert.True((bool?)fields["premium"]["readOnly"]);
        Assert.True((bool?)fields["label"]["readOnly"]);
        Assert.True((bool?)fields["status"]["readOnly"]);
        Assert.False(fields["sku"].ContainsKey("readOnly"));
        Assert.False(fields["price"].ContainsKey("readOnly"));
        // The computed fields stay in the final untitled section of the detail page.
        var last = detail["sections"]!.AsArray()[^1]!;
        Assert.Null(last["title"]);
        Assert.Equal(["status", "premium", "label"], last["fields"]!.AsArray().Select(f => (string)f!));
    }

    [Fact]
    public void Product_form_fields_leave_computed_fields_off_the_create_page()
    {
        var create = Pilot.Page(Metadata(), "ProductCreate");
        Assert.Equal(["sku", "name", "price"], create.Fields!.Select(f => f.Field));
        Assert.Equal(["Identity", "Pricing"], create.Sections!.Select(s => s.Title?.Text));
        Assert.Equal("catalogue.pages.ProductDetail.sections.2", create.Sections![1].Title!.Key);
    }

    [Fact]
    public void Default_single_section_create_page_has_no_computed_fields()
    {
        var m = Metadata(sections: false);
        var create = Pilot.Page(m, "ProductCreate");
        var section = Assert.Single(create.Sections!);
        Assert.Null(section.Title);
        Assert.Equal(["sku", "name", "price"], section.Fields);
        Assert.Equal(["sku", "name", "price", "status", "premium", "label"], Pilot.Page(m, "ProductDetail").Fields!.Select(f => f.Field));
    }

    [Fact]
    public void Field_that_is_not_stored_is_not_sortable_on_the_computed_list_page()
    {
        var list = Pilot.JsonPage(Metadata(), "ProductList");
        var columns = list["columns"]!.AsArray().ToDictionary(c => (string)c!["field"]!, c => c!.AsObject());
        Assert.Equal(["sku", "name", "price", "status", "premium", "label"], columns.Keys);
        Assert.True((bool?)columns["premium"]["sortable"]);
        Assert.False(columns["label"].ContainsKey("sortable"));
        Assert.Equal("string", (string?)columns["label"]["type"]);
        Assert.All(columns.Where(c => c.Key != "label"), c => Assert.True((bool?)c.Value["sortable"]));
    }

    [Fact]
    public void Field_that_is_not_stored_is_not_offered_as_a_filter()
    {
        var page = Pilot.Page(Metadata(), "ProductsByName");
        Assert.Equal(["sku", "premium"], page.Filters!.Select(f => f.Field));
        Assert.True(page.Columns!.Single(c => c.Field == "premium").Sortable);
    }

    [Fact]
    public void Grid_with_only_filters_that_are_not_stored_has_no_filters()
    {
        var model = Model();
        var ui = new UiOverrides([new FeatureUi(C,
            [new PageDef("ProductsByName", C, PageTemplate.List, new GridDef("Catalogue.AllProducts", ["sku"], ["label"]), null)], null)]);
        Assert.Null(Pilot.Page(EffectiveUi.Compute(model, ui), "ProductsByName").Filters);
    }
}
