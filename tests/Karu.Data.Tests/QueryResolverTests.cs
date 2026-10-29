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
        Assert.Equal(["id", "sku", "name", "price", "warrantyMonths"], q.Select.Select(s => s.Path));
        Assert.Equal(["c0", "c1", "c2", "c3", "c4"], q.Select.Select(s => s.OutputName));
        Assert.Equal("t0", q.RootAlias);
        Assert.Empty(q.Joins);
        Assert.Equal(20, q.Limit);
        Assert.Equal(0, q.Offset);
        var sort = Assert.Single(q.OrderBy);
        Assert.Equal("id", sort.Field.Path);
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
            s => { Assert.Equal("name", s.Field.Path); Assert.True(s.Descending); },
            s => { Assert.Equal("id", s.Field.Path); Assert.False(s.Descending); });
    }

    [Fact]
    public void DeletedAt_is_neither_selected_nor_sortable()
    {
        Assert.DoesNotContain("deletedAt", QueryResolver.ListQuery(Product, new ListRequest()).Query!.Select.Select(s => s.Path));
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

    [Fact]
    public void Every_list_query_filters_live_rows_first()
    {
        var q = QueryResolver.ListQuery(Product, new ListRequest()).Query!;
        AssertLiveFirst(q);
    }

    internal static void AssertLiveFirst(ResolvedQuery q)
    {
        var all = Assert.IsType<RAll>(q.Where);
        var live = Assert.IsType<RCompare>(all.Items[0]);
        Assert.Equal(("t0", "deleted_at", Op.IsNull, (object?)true), (live.Field.TableAlias, live.Field.Column, live.Op, live.Value));
    }
}

/// <summary>Resolver behaviour on a model with references and queries (fixtures/catalogue).</summary>
public class ReferenceQueryResolverTests
{
    private static string Fixture([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.Combine(Path.GetDirectoryName(here)!, "fixtures", "catalogue");

    private static readonly Lazy<AppModel> LazyModel = new(() =>
    {
        var result = Karu.Model.MetamodelBuilder.Build(Fixture());
        Assert.False(result.HasErrors, string.Join("\n", result.Diagnostics));
        return result.Model!;
    });

    private static AppModel Model => LazyModel.Value;
    private static EntityDef Entity(string name) => Model.FindEntity("Catalogue." + name)!;
    private static QueryDef Query(string name) => Model.FindQuery("catalogue", name)!;

    /// <summary>Marks converted values, so tests see that conversion ran.</summary>
    private sealed class TaggingConverter : Karu.Data.Dialect.IValueConverter
    {
        public object? ToDb(FieldDef field, object? value) => value is decimal d ? (double)d : value;
        public object? FromDb(FieldDef field, object? stored) => stored;
    }

    private static QueryResolution Named(string name, ListRequest? request = null) =>
        QueryResolver.NamedQuery(Model, Query(name), request ?? new ListRequest(), new TaggingConverter());

    private static string[] Sort(ResolvedQuery q) =>
        q.OrderBy.Select(s => $"{s.Field.TableAlias}.{s.Field.Column}{(s.Descending ? " desc" : "")}").ToArray();

    [Fact]
    public void One_join_per_distinct_prefix_with_path_aliases()
    {
        var q = Named("ProductTree").Query!;
        Assert.Equal("t0", q.RootAlias);
        Assert.Equal("catalogue_product", q.Table);
        Assert.Equal(
        [
            new ResolvedJoin("j_category", "catalogue_category", "t0", "category_id", "id"),
            new ResolvedJoin("j_category_parent", "catalogue_category", "j_category", "parent_id", "id"),
            new ResolvedJoin("j_brand", "catalogue_brand", "t0", "brand_id", "id"),
        ], q.Joins);
    }

    [Fact]
    public void Named_query_selects_id_paths_and_display_with_output_names()
    {
        var q = Named("ProductTree").Query!;
        Assert.Equal(["id", "name", "category.name", "category.parent.name", "brand", "brand.name"], q.Select.Select(f => f.Path));
        Assert.Equal(["c0", "c1", "c2", "c3", "c4", "c5"], q.Select.Select(f => f.OutputName));
        Assert.Equal(["t0", "t0", "j_category", "j_category_parent", "t0", "j_brand"], q.Select.Select(f => f.TableAlias));
        Assert.Equal([null, null, null, null, null, "brand"], q.Select.Select(f => f.DisplayOf));
        Assert.Equal(FieldType.Ref, q.Select[4].Field.Type);
        Assert.Equal("brand_id", q.Select[4].Column);
    }

    [Fact]
    public void Named_query_conditions_follow_the_live_filter_with_paths_escaping_and_conversion()
    {
        var q = Named("ProductTree").Query!;
        QueryResolverTests.AssertLiveFirst(q);
        var top = Assert.IsType<RAll>(q.Where);
        Assert.Equal(2, top.Items.Count);
        var user = Assert.IsType<RAll>(top.Items[1]);
        var starts = Assert.IsType<RCompare>(user.Items[0]);
        Assert.Equal(("j_brand", "name", Op.StartsWith), (starts.Field.TableAlias, starts.Field.Column, starts.Op));
        Assert.Equal("Lum\\%\\_%", starts.Value);
        var priceIn = Assert.IsType<RCompare>(user.Items[1]);
        Assert.Equal(Op.In, priceIn.Op);
        Assert.Equal([10d, 20.5d], Assert.IsAssignableFrom<IEnumerable<object?>>(priceIn.Value).Cast<double>());
        var not = Assert.IsType<RNot>(user.Items[2]);
        var isNull = Assert.IsType<RCompare>(not.Inner);
        Assert.Equal(("j_category", "parent_id", Op.IsNull, (object?)true),
            (isNull.Field.TableAlias, isNull.Field.Column, isNull.Op, isNull.Value));
    }

    [Fact]
    public void Enum_condition_keeps_its_value()
    {
        var q = Named("ActiveProducts").Query!;
        var eq = Assert.IsType<RCompare>(Assert.IsType<RAll>(q.Where).Items[1]);
        Assert.Equal(("status", Op.Eq, (object?)"Active"), (eq.Field.Path, eq.Op, eq.Value));
    }

    [Fact]
    public void Query_without_where_has_only_the_live_filter()
    {
        var q = Named("AllProducts").Query!;
        Assert.Single(Assert.IsType<RAll>(q.Where).Items);
        QueryResolverTests.AssertLiveFirst(q);
    }

    [Fact]
    public void OrderBy_then_id() => Assert.Equal(["t0.name", "t0.id"], Sort(Named("AllProducts").Query!));

    [Fact]
    public void OrderBy_with_dir_and_reference_by_display() =>
        Assert.Equal(["t0.price desc", "j_brand.name", "t0.id"], Sort(Named("ProductTree").Query!));

    [Fact]
    public void No_orderBy_orders_by_id() => Assert.Equal(["t0.id"], Sort(Named("Unordered").Query!));

    [Fact]
    public void Sort_by_selected_path_replaces_orderBy_with_dir()
    {
        var r = Named("AllProducts", new ListRequest(Sort: "brand.name", Dir: "desc"));
        Assert.Equal(["j_brand.name desc", "t0.id"], Sort(r.Query!));
    }

    [Fact]
    public void Sort_by_selected_reference_sorts_by_display()
    {
        Assert.Equal(["j_brand.name", "t0.id"], Sort(Named("ProductTree", new ListRequest(Sort: "brand")).Query!));
        // Slot's display text is its id: sort by the reference column itself.
        Assert.Equal(["t0.slot_id desc", "t0.id"], Sort(Named("Unordered", new ListRequest(Sort: "slot", Dir: "desc")).Query!));
    }

    [Fact]
    public void Sort_by_path_not_selected_lists_the_selectable_paths()
    {
        var r = Named("AllProducts", new ListRequest(Sort: "warrantyMonths"));
        Assert.Null(r.Query);
        var e = Assert.Single(r.Errors);
        Assert.Equal(("sort", "notSelectable"), (e.Parameter, e.Code));
        Assert.Equal("sort must be one of the selected paths: sku, name, brand.name, category.name, price, status.", e.Message);
    }

    [Fact]
    public void Named_query_paging_and_dir_errors()
    {
        var r = Named("AllProducts", new ListRequest(Page: "0", Size: "101", Dir: "up"));
        Assert.Equal(["page", "size", "dir"], r.Errors.Select(e => e.Parameter));
        var ok = Named("AllProducts", new ListRequest("3", "10"));
        Assert.Equal((10, 20), (ok.Query!.Limit, ok.Query.Offset));
    }

    [Fact]
    public void Unset_reference_without_display_join()
    {
        var q = Named("Unordered").Query!;
        Assert.Equal(["id", "name", "slot"], q.Select.Select(f => f.Path));
        Assert.Empty(q.Joins);
    }

    [Fact]
    public void Entity_list_adds_display_joins_for_references()
    {
        var q = QueryResolver.ListQuery(Model, Entity("Product"), new ListRequest()).Query!;
        Assert.Equal(["id", "sku", "name", "brand", "brand.name", "category", "category.name", "price", "warrantyMonths", "status", "slot"],
            q.Select.Select(f => f.Path));
        Assert.Equal("brand", q.Select[4].DisplayOf);
        Assert.Equal("category", q.Select[6].DisplayOf);
        Assert.Equal(["j_brand", "j_category"], q.Joins.Select(j => j.Alias));
        QueryResolverTests.AssertLiveFirst(q);
    }

    [Fact]
    public void Entity_list_sort_by_reference_sorts_by_display_then_id()
    {
        Assert.Equal(["j_brand.name", "t0.id"], Sort(QueryResolver.ListQuery(Model, Entity("Product"), new ListRequest(Sort: "brand")).Query!));
        Assert.Equal(["t0.slot_id", "t0.id"], Sort(QueryResolver.ListQuery(Model, Entity("Product"), new ListRequest(Sort: "slot")).Query!));
        Assert.False(QueryResolver.ListQuery(Model, Entity("Product"), new ListRequest(Sort: "brand.name")).IsValid);
    }

    [Fact]
    public void Self_reference_list_joins_the_same_table()
    {
        var q = QueryResolver.ListQuery(Model, Entity("Category"), new ListRequest()).Query!;
        Assert.Equal(new ResolvedJoin("j_parent", "catalogue_category", "t0", "parent_id", "id"), Assert.Single(q.Joins));
        Assert.Equal(["id", "name", "parent", "parent.name"], q.Select.Select(f => f.Path));
    }

    [Fact]
    public void Entity_list_with_references_needs_the_model() =>
        Assert.Throws<InvalidOperationException>(() => QueryResolver.ListQuery(Entity("Product"), new ListRequest()));

    [Fact]
    public void Lookup_selects_id_and_display_ordered_by_display_then_id()
    {
        var r = QueryResolver.Lookup(Entity("Brand"), null, null);
        var q = r.Query!;
        Assert.Equal(["id", "name"], q.Select.Select(f => f.Path));
        Assert.Equal([null, ""], q.Select.Select(f => f.DisplayOf));
        Assert.Equal(["t0.name", "t0.id"], Sort(q));
        Assert.Equal((20, 0), (q.Limit, q.Offset));
        Assert.Single(Assert.IsType<RAll>(q.Where).Items);
        QueryResolverTests.AssertLiveFirst(q);
    }

    [Fact]
    public void Lookup_q_is_an_escaped_contains_on_the_display_field()
    {
        var q = QueryResolver.Lookup(Entity("Brand"), "lum%", "10").Query!;
        var c = Assert.IsType<RCompare>(Assert.IsType<RAll>(q.Where).Items[1]);
        Assert.Equal(("name", Op.Contains, (object?)"%lum\\%%"), (c.Field.Path, c.Op, c.Value));
        Assert.Equal(10, q.Limit);
    }

    [Fact]
    public void Lookup_display_is_first_string_field()
    {
        var q = QueryResolver.Lookup(Entity("Voucher"), null, null).Query!;
        Assert.Equal(["id", "code"], q.Select.Select(f => f.Path));
    }

    [Fact]
    public void Lookup_with_id_display_matches_q_as_id_or_nothing()
    {
        var q = QueryResolver.Lookup(Entity("Slot"), "12", null).Query!;
        Assert.Equal(["id"], q.Select.Select(f => f.Path));
        Assert.Equal(["t0.id"], Sort(q));
        var eq = Assert.IsType<RCompare>(Assert.IsType<RAll>(q.Where).Items[1]);
        Assert.Equal(("id", Op.Eq, (object?)12L), (eq.Field.Path, eq.Op, eq.Value));

        var none = QueryResolver.Lookup(Entity("Slot"), "abc", null).Query!;
        var isNull = Assert.IsType<RCompare>(Assert.IsType<RAll>(none.Where).Items[1]);
        Assert.Equal(("id", Op.IsNull, (object?)true), (isNull.Field.Path, isNull.Op, isNull.Value));
    }

    [Theory]
    [InlineData("0"), InlineData("101"), InlineData("500"), InlineData("x")]
    public void Lookup_invalid_size_names_size(string size)
    {
        var r = QueryResolver.Lookup(Entity("Brand"), null, size);
        Assert.Null(r.Query);
        Assert.Equal(("size", "invalid"), (Assert.Single(r.Errors).Parameter, r.Errors[0].Code));
    }

    [Fact]
    public void Exists_counts_live_rows_with_the_id()
    {
        var q = QueryResolver.Exists(Entity("Brand"), 7);
        QueryResolverTests.AssertLiveFirst(q);
        var eq = Assert.IsType<RCompare>(Assert.IsType<RAll>(q.Where).Items[1]);
        Assert.Equal(("t0", "id", Op.Eq, (object?)7L), (eq.Field.TableAlias, eq.Field.Column, eq.Op, eq.Value));
        Assert.Null(q.Limit);
        Assert.Empty(q.OrderBy);
        Assert.Empty(q.Joins);
    }

    [Fact]
    public void Like_escaping_escapes_backslash_percent_and_underscore()
    {
        Assert.Equal("a\\\\b\\%c\\_d", LikePattern.Escape("a\\b%c_d"));
        Assert.Equal("%100\\%%", LikePattern.Contains("100%"));
        Assert.Equal("Lum%", LikePattern.StartsWith("Lum"));
    }
}
