using Karu.Metamodel;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>References and named queries at load (model-loading, entity-references, named-queries and soft-delete
/// deltas). Exact locations are pinned by each fixture's expected.txt; these tests pin codes and wording.</summary>
public class ReferenceAndQueryTests
{
    static string Fixture(string name) => Path.Combine(TestPaths.Fixtures, name);

    static Diagnostic Single(string fixture) => Assert.Single(ModelLoader.Load(Fixture(fixture)).Diagnostics);

    [Theory]
    [InlineData("ref-neither-type-nor-ref", Codes.TypeOrRef, "needs exactly one of type, ref or value")]
    [InlineData("ref-with-type", Codes.TypeOrRef, "needs exactly one of type, ref or value")]
    [InlineData("ref-unique", Codes.NotForReference, "'unique' does not apply to reference fields")]
    [InlineData("rule-field-named-deleted-at", Codes.ReservedFieldDeletedAt, "platform provides the deletedAt field")]
    [InlineData("ref-misspelt", Codes.ReferenceUnresolved, "no entity 'Brnd' exists")]
    [InlineData("ref-unknown-feature", Codes.ReferenceUnresolved, "no feature 'Catalog'; did you mean 'Catalogue.Brand'?")]
    [InlineData("ref-cross-feature-unqualified", Codes.ReferenceUnresolved, "write 'Customers.Customer'")]
    [InlineData("ref-to-query", Codes.ReferenceNotEntity, "a reference must name an entity, and 'AllProducts' is a query")]
    [InlineData("ref-column-collision", Codes.StorageCollision, "column 'brand_id'")]
    [InlineData("query-named-like-entity", Codes.DuplicateElementName, "'Product' is already an entity in this feature")]
    [InlineData("query-params", Codes.UnknownKey, "Allowed keys: from, select, where, orderBy, params, sql, columns, reads, unfiltered, maxRows")]
    [InlineData("query-unknown-from", Codes.ReferenceUnresolved, "did you mean 'Product'?")]
    [InlineData("query-misspelt-segment", Codes.QueryPathUnresolved, "'Brand' has no field 'nme'; did you mean 'name'?")]
    [InlineData("query-path-not-reference", Codes.PathNotReference, "'price' is not a reference")]
    [InlineData("query-unknown-enum-value", Codes.ConditionValue, "Draft, Active, Discontinued")]
    [InlineData("query-param-value", Codes.QueryParam, "query 'CheapProducts' declares no parameter 'minPrice'")]
    [InlineData("query-condition-on-reference", Codes.ConditionValue, "only use op: isNull")]
    public void Fixture_yields_one_error_with_code_and_message(string fixture, string code, string text)
    {
        var d = Single(fixture);
        Assert.Equal(Severity.Error, d.Severity);
        Assert.Equal(code, d.Code);
        Assert.Contains(text, d.Message);
    }

    [Fact]
    public void Each_typed_only_key_on_a_reference_is_an_error_at_that_key()
    {
        var diags = ModelLoader.Load(Fixture("ref-typed-keys")).Diagnostics;
        Assert.All(diags, d => Assert.Equal(Codes.NotForReference, d.Code));
        Assert.Equal(["min", "max", "values", "precision", "scale"], diags.Select(d => d.Message.Split('\'')[1]));
    }

    [Fact]
    public void Misspelt_reference_suggests_the_entity()
    {
        var d = Single("ref-misspelt");
        Assert.Contains("did you mean 'Brand'?", d.Message);
        Assert.Equal((8, 21), (d.Line, d.Col));   // at the value Brnd
    }

    [Fact]
    public void Wrong_value_type_and_unresolved_orderBy_path_are_both_reported()
    {
        var diags = ModelLoader.Load(Fixture("query-wrong-value-type")).Diagnostics;
        Assert.Equal([Codes.ConditionValue, Codes.QueryPathUnresolved], diags.Select(d => d.Code));
        Assert.Contains("needs a number", diags[0].Message);
    }

    [Theory]
    [InlineData("references-valid")]
    [InlineData("ref-cross-feature-qualified")]
    public void Valid_reference_models_load_without_diagnostics(string fixture) =>
        Assert.Empty(ModelLoader.Load(Fixture(fixture)).Diagnostics);

    [Fact]
    public void Builder_resolves_references_and_queries()
    {
        var result = MetamodelBuilder.Build(Fixture("references-valid"));
        Assert.Empty(result.Diagnostics);
        var app = result.Model!;

        var product = app.FindEntity("Catalogue.Product")!;
        var brand = product.Field("brand")!;
        Assert.Equal(FieldType.Ref, brand.Type);
        Assert.Equal("brand_id", brand.Column);
        Assert.True(brand.Required);
        Assert.Equal(new ReferenceTarget("Catalogue.Brand", "catalogue_brand"), brand.Target);
        Assert.Equal(new ReferenceTarget("Catalogue.Category", "catalogue_category"), product.Field("category")!.Target);
        var parent = app.FindEntity("Catalogue.Category")!.Field("parent")!;
        Assert.Equal(("parent_id", false), (parent.Column, parent.Required));
        Assert.Equal(new ReferenceTarget("Catalogue.Category", "catalogue_category"), parent.Target);
        Assert.Null(product.Field("price")!.Target);
        Assert.Equal("name", app.FindEntity("Catalogue.Brand")!.DisplayField.Name);

        var feature = Assert.Single(app.Features);
        Assert.Equal(["AllProducts", "ActiveProducts", "ProductTree"], feature.Queries.Select(q => q.Name));

        var all = app.FindQuery("catalogue", "AllProducts")!;
        Assert.Equal(("catalogue", "Catalogue.Product", "Catalogue.AllProducts"), (all.Feature, all.From, all.QualifiedName));
        Assert.Equal(["sku", "name", "brand.name", "category.name", "price", "status"], all.Select);
        Assert.Null(all.Where);
        Assert.Equal([new OrderDef("name")], all.OrderBy);

        var active = app.FindQuery("catalogue", "ActiveProducts")!;
        Assert.Equal("Catalogue.Product", active.From);
        Assert.Equal(new CondCompare("status", CondOp.Eq, "Active"), active.Where);
        Assert.Null(app.FindQuery("catalogue", "CheapProducts"));
        Assert.Null(app.FindQuery("Catalogue", "AllProducts"));

        var tree = app.FindQuery("catalogue", "ProductTree")!;
        Assert.Equal("Catalogue.Product", tree.From);
        Assert.Equal(["name", "category.parent.name", "brand"], tree.Select);
        Assert.Equal([new OrderDef("price", true), new OrderDef("brand.name"), new OrderDef("sku")], tree.OrderBy);
        var where = Assert.IsType<CondAll>(tree.Where);
        Assert.Equal(4, where.Items.Count);
        Assert.Equal(new CondCompare("brand.name", CondOp.StartsWith, "Lum"), where.Items[0]);
        var any = Assert.IsType<CondAny>(where.Items[1]);
        var priceIn = Assert.IsType<CondCompare>(any.Items[0]);
        Assert.Equal(("price", CondOp.In), (priceIn.Path, priceIn.Op));
        Assert.Equal([10m, 20.5m], Assert.IsAssignableFrom<IReadOnlyList<object>>(priceIn.Value).Cast<decimal>());
        var warranty = Assert.IsType<CondCompare>(any.Items[1]);
        Assert.Equal(("warrantyMonths", CondOp.Ge), (warranty.Path, warranty.Op));
        Assert.IsType<long>(warranty.Value);
        Assert.Equal(12L, warranty.Value);
        var not = Assert.IsType<CondNot>(where.Items[2]);
        Assert.Equal(new CondCompare("category.parent", CondOp.IsNull, null), not.Inner);
        var shorthand = Assert.IsType<CondAll>(where.Items[3]);
        Assert.Equal(new CondCompare("category.name", CondOp.Eq, "Televisions"), shorthand.Items[0]);
        var status = Assert.IsType<CondCompare>(shorthand.Items[1]);
        Assert.Equal(CondOp.In, status.Op);
        Assert.Equal(["Draft", "Active"], Assert.IsAssignableFrom<IReadOnlyList<object>>(status.Value).Cast<string>());
    }

    [Fact]
    public void Builder_qualifies_cross_feature_targets()
    {
        var app = MetamodelBuilder.Build(Fixture("ref-cross-feature-qualified")).Model!;
        var customer = app.FindEntity("Orders.Order")!.Field("customer")!;
        Assert.Equal(new ReferenceTarget("Customers.Customer", "customers_customer"), customer.Target);
        var q = app.FindQuery("orders", "OrdersByCustomer")!;
        Assert.Equal("Orders.Order", q.From);
        Assert.Equal([new OrderDef("customer.name")], q.OrderBy);
    }

    [Fact]
    public void Typed_condition_values_cover_every_field_type()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"karu-typed-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(dir, "features", "catalogue"));
        Directory.CreateDirectory(Path.Combine(dir, "infra"));
        try
        {
            File.WriteAllText(Path.Combine(dir, "app.yaml"), "schemaVersion: 1\nname: a\nfeatures: [catalogue]\n");
            File.WriteAllText(Path.Combine(dir, "infra", "datasources.yaml"), "default: { dialect: sqlite, file: a.db }\n");
            File.WriteAllText(Path.Combine(dir, "features", "catalogue", "catalogue.app.yaml"), """
                entities:
                  Item:
                    fields:
                      code: { type: string }
                      count: { type: int }
                      cost: { type: decimal }
                      active: { type: bool }
                      since: { type: date }
                      seen: { type: datetime }
                queries:
                  Typed:
                    from: Item
                    select: [code]
                    where: { code: "42", count: 3, cost: 1.25, active: true, since: 2026-01-31, seen: "2026-01-31T09:30:00Z", id: 7 }
                """);
            var result = MetamodelBuilder.Build(dir);
            Assert.Empty(result.Diagnostics);
            var items = Assert.IsType<CondAll>(result.Model!.FindQuery("catalogue", "Typed")!.Where).Items.Cast<CondCompare>().ToList();
            Assert.Equal<object?>(
                ["42", 3L, 1.25m, true, new DateOnly(2026, 1, 31), new DateTime(2026, 1, 31, 9, 30, 0, DateTimeKind.Utc), 7L],
                items.Select(i => i.Value));
            Assert.Equal(DateTimeKind.Utc, ((DateTime)items[5].Value!).Kind);
        }
        finally { Directory.Delete(dir, true); }
    }
}
