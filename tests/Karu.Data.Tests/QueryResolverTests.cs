using Karu.Data.Query;
using Karu.Data.Schema;
using Karu.Metamodel;

namespace Karu.Data.Tests;

public class QueryResolverTests
{
    private static FieldDef F(string name, FieldType type, string column, bool unique = false, bool required = false) =>
        new(name, type, column, Label.ForField("catalogue", "Product", name), required, unique);

    internal static readonly EntityDef Product = new("catalogue", "Product",
    [
        F("sku", FieldType.String, "sku", unique: true, required: true),
        F("name", FieldType.String, "name", required: true),
        F("price", FieldType.Decimal, "price", required: true),
        F("warrantyMonths", FieldType.Int, "warranty_months", required: true),
    ]);

    [Fact]
    public void Default_list()
    {
        var r = QueryResolver.ListQuery(Product, new ListRequest());
        Assert.True(r.IsValid);
        var q = r.Query!;
        Assert.Equal("catalogue_product", q.Table);
        Assert.Equal(["id", "sku", "name", "price", "warrantyMonths"], q.Select.Select(s => s.Name));
        Assert.Equal(20, q.Limit);
        Assert.Equal(0, q.Offset);
        var sort = Assert.Single(q.OrderBy);
        Assert.Equal("id", sort.Field.Name);
        Assert.False(sort.Descending);
        Assert.Equal((1, 20), (r.Page, r.Size));
    }

    [Fact]
    public void Sorted_second_page_ends_with_id()
    {
        var r = QueryResolver.ListQuery(Product, new ListRequest("2", "10", "name", "desc"));
        var q = r.Query!;
        Assert.Equal(10, q.Limit);
        Assert.Equal(10, q.Offset);
        Assert.Collection(q.OrderBy,
            s => { Assert.Equal("name", s.Field.Name); Assert.True(s.Descending); },
            s => { Assert.Equal("id", s.Field.Name); Assert.False(s.Descending); });
    }

    [Fact]
    public void DeletedAt_is_neither_selected_nor_sortable()
    {
        Assert.DoesNotContain("deletedAt", QueryResolver.ListQuery(Product, new ListRequest()).Query!.Select.Select(s => s.Name));
        var r = QueryResolver.ListQuery(Product, new ListRequest(Sort: "deletedAt"));
        Assert.False(r.IsValid);
    }

    [Fact]
    public void Unknown_sort_field_is_rejected_naming_sort()
    {
        var r = QueryResolver.ListQuery(Product, new ListRequest(Sort: "cost"));
        Assert.Null(r.Query);
        Assert.Equal("sort", Assert.Single(r.Errors).Parameter);
    }

    [Fact]
    public void Bad_dir_and_size_are_each_reported()
    {
        var r = QueryResolver.ListQuery(Product, new ListRequest(Size: "500", Dir: "up"));
        Assert.Null(r.Query);
        Assert.Equal(["size", "dir"], r.Errors.Select(e => e.Parameter));
    }

    [Theory]
    [InlineData("0"), InlineData("-1"), InlineData("abc"), InlineData("")]
    public void Bad_page_is_rejected(string page)
    {
        var r = QueryResolver.ListQuery(Product, new ListRequest(Page: page));
        Assert.Equal("page", Assert.Single(r.Errors).Parameter);
    }

    [Fact]
    public void Size_100_is_allowed_and_101_is_not()
    {
        Assert.True(QueryResolver.ListQuery(Product, new ListRequest(Size: "100")).IsValid);
        Assert.False(QueryResolver.ListQuery(Product, new ListRequest(Size: "101")).IsValid);
    }

    [Fact]
    public void Product_schema_has_one_table_and_one_unique_index_on_sku()
    {
        var ops = SchemaOperation.ForNewEntity(Product);
        Assert.Equal(2, ops.Count);
        Assert.Equal(Product, Assert.IsType<CreateTable>(ops[0]).Entity);
        var idx = Assert.IsType<CreateUniqueIndex>(ops[1]);
        Assert.Equal(("catalogue_product", "sku"), (idx.Table, idx.Column));
        Assert.Equal("ux_catalogue_product_sku", idx.IndexName);
    }
}
