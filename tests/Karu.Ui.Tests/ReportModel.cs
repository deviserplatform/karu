using Karu.Metamodel;
using Karu.Metamodel.Ui;

namespace Karu.Ui.Tests;

/// <summary>The pilot catalogue plus the add-sql-queries pieces, built in code: AllProducts with the optional decimal
/// parameter maxPrice, ProductsOfBrand with the required reference parameter brand, and the sql query BrandSummary
/// (permission Manager, parameter minPrice, columns brand, products, averagePrice) with the pages ProductList,
/// ProductsOfBrandList and BrandSummaryReport.</summary>
internal static class ReportModel
{
    const string C = Pilot.C;

    static FieldDef Param(string name, FieldType type, string? target = null) =>
        new(name, type, type == FieldType.Ref ? Naming.ReferenceColumn(name) : Naming.Column(name),
            new Label($"{C}.queries.{(name == "maxPrice" ? "AllProducts" : name == "brand" ? "ProductsOfBrand" : "BrandSummary")}.params.{name}", Naming.LabelText(name)),
            target: target == null ? null : new ReferenceTarget($"Catalogue.{target}", Naming.Table(C, target)));

    static SqlColumnDef Column(string name, FieldType type, int scale = 2) =>
        new(name, new FieldDef(name, type, Naming.Column(name), new Label($"{C}.queries.BrandSummary.columns.{name}", Naming.LabelText(name)), scale: scale));

    public static SqlQueryDef BrandSummary(string[]? roles = null, int maxRows = SqlQueryDef.DefaultMaxRows, bool withParams = true) => new(
        "BrandSummary", C, "BrandSummary", withParams ? [new QueryParamDef("minPrice", Param("minPrice", FieldType.Decimal), true)] : [],
        [Column("brand", FieldType.String), Column("products", FieldType.Int), Column("averagePrice", FieldType.Decimal)],
        ["Catalogue.Product", "Catalogue.Brand"], false, maxRows, roles ?? ["Manager"],
        new Dictionary<string, SqlFileDef> { ["sqlite"] = new("features/catalogue/BrandSummary.sqlite.sql", "select 1") });

    public static AppModel Model(bool roles = true, SqlQueryDef? sql = null)
    {
        var model = Pilot.Model(roles);
        var feature = model.Features.Single();
        var all = feature.Queries.Single() with { Params = [new QueryParamDef("maxPrice", Param("maxPrice", FieldType.Decimal), false)] };
        var ofBrand = new QueryDef("ProductsOfBrand", C, "Catalogue.Product", ["sku", "name"], null, [new OrderDef("name")])
        {
            Params = [new QueryParamDef("brand", Param("brand", FieldType.Ref, "Brand"), true)],
        };
        return model with { Features = [feature with { Queries = [all, ofBrand], SqlQueries = [sql ?? BrandSummary()] }] };
    }

    public static PageDef ReportPage(string name = "BrandSummaryReport") => new(name, C, PageTemplate.List,
        new GridDef("Catalogue.BrandSummary", ["brand", "products", "averagePrice"], []), null);

    public static PageDef ProductsOfBrandList() => new("ProductsOfBrandList", C, PageTemplate.List,
        new GridDef("Catalogue.ProductsOfBrand", ["sku", "name"], []), null);

    public static UiOverrides Ui(IReadOnlyList<NavGroupDef>? navigation = null) => new(
    [
        new FeatureUi(C, [Pilot.ProductList(), Pilot.ProductDetail(), ProductsOfBrandList(), ReportPage()],
            navigation ?? [new NavGroupDef("Catalogue", [new(C, "ProductList"), new(C, "BrandList"), new(C, "CategoryList"),
                new(C, "ProductsOfBrandList"), new(C, "BrandSummaryReport")])])
        {
            Actions = [new ActionHintDef("PublishProduct", "primary", false, false), new ActionHintDef("DiscontinueProduct", "danger", true, false)],
        },
    ]);
}
