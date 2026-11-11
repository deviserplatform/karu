using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Metamodel;

namespace Karu.Data.Tests;

/// <summary>add-conditions-audit-row-filter D8: the row filter parameter of <see cref="QueryResolver"/> on a code-built
/// model. The WHERE is <c>RAll([live, rest, filter])</c> with absent parts left out, and a null filter changes nothing.</summary>
public class RowFilterResolverTests
{
    private static FieldDef F(string entity, string name, FieldType type, bool required = false, IReadOnlyList<string>? values = null) =>
        new(name, type, Naming.Column(name), Label.ForField("catalogue", entity, name), required: required,
            enumValues: values, precision: 12, scale: 2);

    private static FieldDef Ref(string entity, string name, string target) =>
        new(name, FieldType.Ref, Naming.ReferenceColumn(name), Label.ForField("catalogue", entity, name),
            target: new ReferenceTarget("Catalogue." + target, Naming.Table("catalogue", target)));

    private static readonly EntityDef Brand = new("catalogue", "Brand", [F("Brand", "name", FieldType.String, required: true)]);
    private static readonly EntityDef Product = new("catalogue", "Product",
    [
        F("Product", "sku", FieldType.String, required: true),
        F("Product", "name", FieldType.String, required: true),
        Ref("Product", "brand", "Brand"),
        F("Product", "price", FieldType.Decimal),
        F("Product", "status", FieldType.Enum, required: true, values: ["Draft", "Active", "Discontinued"]),
    ]);

    private static readonly QueryDef Active = new("ActiveProducts", "catalogue", "Catalogue.Product",
        ["sku", "name", "brand.name", "price", "status"], new CondCompare("price", CondOp.Ge, 1m), [new OrderDef("name")]);
    private static readonly QueryDef All = new("AllProducts", "catalogue", "Catalogue.Product",
        ["sku", "name", "price", "status"], null, [new OrderDef("name")]);

    private static readonly AppModel Model = new("t", "T",
        [new FeatureDef("catalogue", "Catalogue", [Brand, Product], [Active, All])],
        new DataSourceDef("default", "sqlite", null));

    private static readonly string[] Allowed = ["sku", "name", "brand", "brand.name", "price", "status"];

    private sealed class IdentityConverter : IValueConverter
    {
        public object? ToDb(FieldDef field, object? value) => value;
        public object? FromDb(FieldDef field, object? stored) => stored;
    }

    private static readonly IdentityConverter Values = new();
    private static readonly ConditionDef NotDraft = new CondCompare("status", CondOp.Ne, "Draft");
    private static readonly ConditionDef BrandLu = new CondCompare("brand.name", CondOp.StartsWith, "Lu");

    private static (string, Op, object?) Tuple(RCondition c)
    {
        var cmp = Assert.IsType<RCompare>(c);
        return (cmp.Field.Path, cmp.Op, cmp.Value);
    }

    private static RAll Top(ResolvedQuery q)
    {
        QueryResolverTests.AssertLiveFirst(q);
        return Assert.IsType<RAll>(q.Where);
    }

    [Fact]
    public void Entity_list_is_live_then_filter()
    {
        var r = QueryResolver.ListQuery(Model, Product, new ListRequest(), NotDraft, Values);
        Assert.True(r.IsValid);
        var top = Top(r.Query!);
        Assert.Equal(2, top.Items.Count);
        Assert.Equal(("status", Op.Ne, (object?)"Draft"), Tuple(top.Items[1]));
    }

    [Fact]
    public void Named_query_with_view_and_user_filters_has_the_filter_last_at_the_top_level()
    {
        var request = new ListRequest
        {
            View = new CondCompare("status", CondOp.Eq, "Draft"), Filters = ["sku:startsWith:tv"], AllowedFilters = Allowed,
        };
        var r = QueryResolver.NamedQuery(Model, Active, request, Values, NotDraft);
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        var top = Top(r.Query!);
        Assert.Equal(3, top.Items.Count);
        var rest = Assert.IsType<RAll>(top.Items[1]);
        Assert.Collection(rest.Items,
            w => Assert.Equal(("price", Op.Ge, (object?)1m), Tuple(w)),
            v => Assert.Equal(("status", Op.Eq, (object?)"Draft"), Tuple(v)),
            f => Assert.Equal(("sku", Op.StartsWith, (object?)"tv%"), Tuple(f)));
        Assert.Equal(("status", Op.Ne, (object?)"Draft"), Tuple(top.Items[2]));
    }

    [Fact]
    public void Named_query_without_where_view_or_filters_has_live_then_filter()
    {
        var r = QueryResolver.NamedQuery(Model, All, new ListRequest(), Values, NotDraft);
        var top = Top(r.Query!);
        Assert.Equal(2, top.Items.Count);
        Assert.Equal(("status", Op.Ne, (object?)"Draft"), Tuple(top.Items[1]));
    }

    [Fact]
    public void Lookup_is_live_then_search_then_filter()
    {
        var r = QueryResolver.Lookup(Model, Product, "ab", null, NotDraft, Values);
        Assert.True(r.IsValid);
        var top = Top(r.Query!);
        Assert.Equal(3, top.Items.Count);
        Assert.Equal(("name", Op.Contains, (object?)"%ab%"), Tuple(top.Items[1]));
        Assert.Equal(("status", Op.Ne, (object?)"Draft"), Tuple(top.Items[2]));

        var noSearch = Top(QueryResolver.Lookup(Model, Product, null, null, NotDraft, Values).Query!);
        Assert.Equal(2, noSearch.Items.Count);
        Assert.Equal(("status", Op.Ne, (object?)"Draft"), Tuple(noSearch.Items[1]));
    }

    [Fact]
    public void ById_is_live_then_id_then_filter()
    {
        var q = QueryResolver.ById(Model, Product, 7, NotDraft, Values);
        var top = Top(q);
        Assert.Equal(3, top.Items.Count);
        Assert.Equal(("id", Op.Eq, (object?)7L), Tuple(top.Items[1]));
        Assert.Equal(("status", Op.Ne, (object?)"Draft"), Tuple(top.Items[2]));
        Assert.Equal(1, q.Limit);
    }

    [Fact]
    public void Reference_path_in_the_filter_adds_its_join_once()
    {
        // The entity list joins brand for the display column; the filter reuses that join.
        var list = QueryResolver.ListQuery(Model, Product, new ListRequest(), BrandLu, Values).Query!;
        Assert.Single(list.Joins, j => j.Alias == "j_brand");
        Assert.Single(list.Joins);

        // The named query selects brand.name too, and the filter uses it a second time.
        var twice = new CondAll([BrandLu, new CondNot(new CondCompare("brand.name", CondOp.Eq, "Luxe"))]);
        var named = QueryResolver.NamedQuery(Model, Active, new ListRequest(), Values, twice).Query!;
        Assert.Single(named.Joins);

        // Without any other use the filter creates the join itself.
        var byId = QueryResolver.ById(Model, Product, 1, BrandLu, Values);
        Assert.Single(byId.Joins, j => j.Alias == "j_brand");
        var lookup = QueryResolver.Lookup(Model, Product, null, null, BrandLu, Values).Query!;
        Assert.Single(lookup.Joins, j => j.Alias == "j_brand");
        Assert.Equal("j_brand", Assert.IsType<RCompare>(Top(lookup).Items[1]).Field.TableAlias);
    }

    [Fact]
    public void Null_filter_resolves_exactly_as_without_one()
    {
        var request = new ListRequest(Page: "2", Size: "5") { Filters = ["sku:startsWith:tv"], AllowedFilters = Allowed, Sort = "name" };
        Assert.Equal(Describe(QueryResolver.ListQuery(Model, Product, new ListRequest(Page: "2", Size: "5")).Query!),
            Describe(QueryResolver.ListQuery(Model, Product, new ListRequest(Page: "2", Size: "5"), null, Values).Query!));
        Assert.Equal(Describe(QueryResolver.ById(Model, Product, 3)), Describe(QueryResolver.ById(Model, Product, 3, null, Values)));
        Assert.Equal(Describe(QueryResolver.NamedQuery(Model, Active, request, Values).Query!),
            Describe(QueryResolver.NamedQuery(Model, Active, request, Values, null).Query!));
        Assert.Equal(Describe(QueryResolver.Lookup(Product, "x", "5").Query!),
            Describe(QueryResolver.Lookup(Model, Product, "x", "5").Query!));
        Assert.Equal(Describe(QueryResolver.Lookup(Product, null, null).Query!),
            Describe(QueryResolver.Lookup(Model, Product, null, null, null, Values).Query!));
        // And the plain entity list is the live rule alone, as before.
        Assert.Single(Top(QueryResolver.ListQuery(Model, Product, new ListRequest()).Query!).Items);
    }

    [Fact]
    public void Filter_values_are_converted_with_the_converter()
    {
        var r = QueryResolver.ListQuery(Model, Product, new ListRequest(),
            new CondCompare("price", CondOp.Ge, 10.5m), new Doubling());
        Assert.Equal(("price", Op.Ge, (object?)21m), Tuple(Top(r.Query!).Items[1]));
    }

    [Fact]
    public void A_filter_needs_the_converter()
    {
        Assert.Throws<ArgumentNullException>(() => QueryResolver.ListQuery(Model, Product, new ListRequest(), NotDraft));
        Assert.Throws<ArgumentNullException>(() => QueryResolver.ById(Model, Product, 1, NotDraft));
        Assert.Throws<ArgumentNullException>(() => QueryResolver.Lookup(Model, Product, null, null, NotDraft));
    }

    [Fact]
    public void Invalid_request_still_returns_errors_with_a_filter()
    {
        var r = QueryResolver.ListQuery(Model, Product, new ListRequest(Page: "0"), NotDraft, Values);
        Assert.False(r.IsValid);
    }

    private sealed class Doubling : IValueConverter
    {
        public object? ToDb(FieldDef field, object? value) => value is decimal d ? d * 2 : value;
        public object? FromDb(FieldDef field, object? stored) => stored;
    }

    private static string Describe(ResolvedQuery q) => string.Join(" | ",
        q.Table, q.RootAlias,
        string.Join(",", q.Select.Select(f => $"{f.TableAlias}.{f.Column}:{f.OutputName}:{f.DisplayOf}")),
        string.Join(",", q.Joins),
        q.Where is null ? "" : Cond(q.Where),
        string.Join(",", q.OrderBy.Select(s => $"{s.Field.TableAlias}.{s.Field.Column}:{s.Descending}")),
        q.Limit, q.Offset);

    private static string Cond(RCondition c) => c switch
    {
        RAll a => "all(" + string.Join(",", a.Items.Select(Cond)) + ")",
        RAny a => "any(" + string.Join(",", a.Items.Select(Cond)) + ")",
        RNot n => "not(" + Cond(n.Inner) + ")",
        RCompare cmp => $"{cmp.Field.TableAlias}.{cmp.Field.Column} {cmp.Op} {cmp.Value}",
        _ => c.GetType().Name,
    };
}
