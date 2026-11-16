using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Metamodel;

namespace Karu.Data.Tests;

/// <summary>add-sql-queries design D9: parameters in <see cref="QueryResolver.NamedQuery"/>, on a code-built model with a
/// pass-through converter (the providers' tests run the same on real databases).</summary>
public class QueryParamResolverTests
{
    private static FieldDef F(string entity, string name, FieldType type, bool required = false, IReadOnlyList<string>? values = null) =>
        new(name, type, Naming.Column(name), Label.ForField("catalogue", entity, name), required: required,
            enumValues: values, precision: 12, scale: 2);

    private static readonly EntityDef Brand = new("catalogue", "Brand", [F("Brand", "name", FieldType.String, required: true)]);
    private static readonly EntityDef Product = new("catalogue", "Product",
    [
        F("Product", "sku", FieldType.String, required: true),
        F("Product", "name", FieldType.String, required: true),
        new FieldDef("brand", FieldType.Ref, "brand_id", Label.ForField("catalogue", "Product", "brand"),
            target: new ReferenceTarget("Catalogue.Brand", "catalogue_brand")),
        F("Product", "price", FieldType.Decimal),
        F("Product", "status", FieldType.Enum, required: true, values: ["Draft", "Active", "Discontinued"]),
    ]);

    private static readonly string[] Select = ["sku", "name", "price"];

    private static CondCompare Par(string path, CondOp op, string name) => new(path, op, new ParamRef(name));

    private static QueryDef Q(string name, ConditionDef where, params QueryParamDef[] ps) =>
        new(name, "catalogue", "Catalogue.Product", Select, where, [new OrderDef("name")]) { Params = ps };

    private static readonly QueryParamDef MaxPrice = QueryParamsTests.Def("maxPrice", FieldType.Decimal, query: "Cheap");
    private static readonly QueryParamDef BrandParam = QueryParamsTests.Def("brand", FieldType.Ref, required: true, target: "Brand", query: "OfBrand");

    private static readonly QueryDef Cheap = Q("Cheap", Par("price", CondOp.Le, "maxPrice"), MaxPrice);
    private static readonly QueryDef OfBrand = Q("OfBrand", Par("brand", CondOp.Eq, "brand"), BrandParam);
    private static readonly QueryDef Contains = Q("Named", Par("name", CondOp.Contains, "text"), QueryParamsTests.Def("text", FieldType.String, query: "Named"));
    private static readonly QueryDef Mixed = Q("Mixed",
        new CondAll([new CondCompare("status", CondOp.Eq, "Active"), Par("price", CondOp.Le, "maxPrice")]), MaxPrice);
    private static readonly QueryDef Plain = new("Plain", "catalogue", "Catalogue.Product", Select, null, [new OrderDef("name")]);

    private static readonly AppModel Model = new("t", "T",
        [new FeatureDef("catalogue", "Catalogue", [Brand, Product], [Cheap, OfBrand, Contains, Mixed, Plain])],
        new DataSourceDef("default", "sqlite", null));

    private sealed class IdentityConverter : IValueConverter
    {
        public object? ToDb(FieldDef field, object? value) => value;
        public object? FromDb(FieldDef field, object? stored) => stored;
    }

    private static ListRequest R(params (string Name, string Value)[] ps) =>
        new() { Params = QueryParamsTests.Raw(ps) };

    private static QueryResolution Resolve(QueryDef query, ListRequest request, ConditionDef? rowFilter = null) =>
        QueryResolver.NamedQuery(Model, query, request, new IdentityConverter(), rowFilter);

    private static ResolvedQuery Valid(QueryDef query, ListRequest request, ConditionDef? rowFilter = null)
    {
        var r = Resolve(query, request, rowFilter);
        Assert.True(r.IsValid, string.Join("; ", r.Errors.Select(e => $"{e.Parameter} {e.Code}")));
        return r.Query!;
    }

    private static RCompare Only(ResolvedQuery q)
    {
        QueryResolverTests.AssertLiveFirst(q);
        var all = Assert.IsType<RAll>(q.Where);
        return Assert.IsType<RCompare>(all.Items[1]);
    }

    [Fact]
    public void A_supplied_parameter_becomes_a_typed_value_in_the_condition()
    {
        var c = Only(Valid(Cheap, R(("maxPrice", "250.50"))));
        Assert.Equal(("price", Op.Le, (object?)250.50m), (c.Field.Path, c.Op, c.Value));
        Assert.IsType<decimal>(c.Value);
    }

    [Fact]
    public void An_omitted_parameter_resolves_exactly_as_the_query_without_where()
    {
        var omitted = Valid(Cheap, new ListRequest());
        var plain = Valid(Plain, new ListRequest());
        Assert.Equal(Describe(plain), Describe(omitted));
        Assert.Equal(Describe(plain), Describe(Valid(Cheap, R(("maxPrice", "")))));
        var live = Assert.IsType<RAll>(omitted.Where);
        Assert.Single(live.Items); // only the live-row condition
    }

    [Fact]
    public void Omitting_inside_all_leaves_the_literal_comparison()
    {
        var q = Valid(Mixed, new ListRequest());
        QueryResolverTests.AssertLiveFirst(q);
        var rest = Assert.IsType<RAll>(Assert.IsType<RAll>(q.Where).Items[1]); // the where's own all, one item left
        var c = Assert.IsType<RCompare>(Assert.Single(rest.Items));
        Assert.Equal(("status", Op.Eq, (object?)"Active"), (c.Field.Path, c.Op, c.Value));
        var both = Assert.IsType<RAll>(Assert.IsType<RAll>(Valid(Mixed, R(("maxPrice", "5"))).Where).Items[1]);
        Assert.Equal(2, both.Items.Count);
    }

    [Fact]
    public void Contains_on_a_parameter_is_escaped_like_a_literal()
    {
        var c = Only(Valid(Contains, R(("text", "50%_\\"))));
        Assert.Equal((Op.Contains, (object?)LikePattern.Contains("50%_\\")), (c.Op, c.Value));
        Assert.NotEqual("%50%_\\%", c.Value);
    }

    [Fact]
    public void A_ref_parameter_compares_the_foreign_key_with_the_id()
    {
        var q = Valid(OfBrand, R(("brand", "7")));
        var c = Only(q);
        Assert.Equal(("t0", "brand_id", Op.Eq, (object?)7L), (c.Field.TableAlias, c.Field.Column, c.Op, c.Value));
        Assert.Empty(q.Joins);
        var ne = Only(Valid(Q("NotBrand", Par("brand", CondOp.Ne, "brand"), QueryParamsTests.Def("brand", FieldType.Ref, target: "Brand")), R(("brand", "7"))));
        Assert.Equal(("brand_id", Op.Ne, (object?)7L), (ne.Field.Column, ne.Op, ne.Value));
    }

    [Fact]
    public void A_required_parameter_is_never_pruned()
    {
        var r = Resolve(OfBrand, new ListRequest());
        Assert.Null(r.Query);
        var e = Assert.Single(r.Errors);
        Assert.Equal(("p.brand", "paramRequired", "Brand is required."), (e.Parameter, e.Code, e.Message));
    }

    [Fact]
    public void A_user_filter_and_a_view_come_after_the_parameter_condition_and_the_row_filter_last()
    {
        var rowFilter = new CondCompare("status", CondOp.Ne, "Draft");
        var request = new ListRequest
        {
            Params = QueryParamsTests.Raw(("maxPrice", "100")),
            View = new CondCompare("status", CondOp.Eq, "Active"),
            Filters = ["sku:startsWith:p"],
            AllowedFilters = ["sku"],
        };
        var q = Valid(Cheap, request, rowFilter);
        var top = Assert.IsType<RAll>(q.Where);
        Assert.Equal(3, top.Items.Count);
        Assert.Equal(["price", "status", "sku"], Assert.IsType<RAll>(top.Items[1]).Items.Select(i => ((RCompare)i).Field.Path));
        var last = Assert.IsType<RCompare>(top.Items[2]);
        Assert.Equal((Op.Ne, (object?)"Draft"), (last.Op, last.Value));
    }

    [Fact]
    public void Omitted_parameter_keeps_the_view_the_filters_and_the_row_filter()
    {
        var request = new ListRequest
        {
            View = new CondCompare("status", CondOp.Eq, "Active"), Filters = ["sku:startsWith:p"], AllowedFilters = ["sku"],
        };
        var top = Assert.IsType<RAll>(Valid(Cheap, request, new CondCompare("status", CondOp.Ne, "Draft")).Where);
        Assert.Equal(["status", "sku"], Assert.IsType<RAll>(top.Items[1]).Items.Select(i => ((RCompare)i).Field.Path));
        Assert.Equal(3, top.Items.Count);
    }

    [Fact]
    public void Value_errors_come_all_at_once_as_422_codes()
    {
        var q = Q("Two", new CondAll([Par("price", CondOp.Le, "maxPrice"), Par("brand", CondOp.Eq, "brand")]), MaxPrice, BrandParam);
        var r = Resolve(q, R(("maxPrice", "cheap")));
        Assert.Equal([("p.maxPrice", "paramInvalid"), ("p.brand", "paramRequired")], r.Errors.Select(e => (e.Parameter, e.Code)));
        Assert.Equal("Max price needs a number such as 12.50.", r.Errors[0].Message);
    }

    [Fact]
    public void Value_errors_are_dropped_when_the_request_has_another_error()
    {
        foreach (var request in new[]
        {
            new ListRequest(Page: "0") { Params = QueryParamsTests.Raw(("maxPrice", "cheap")) },
            new ListRequest(Size: "0") { Params = QueryParamsTests.Raw(("maxPrice", "cheap")) },
            new ListRequest(Sort: "nope") { Params = QueryParamsTests.Raw(("maxPrice", "cheap")) },
            new ListRequest(Dir: "up") { Params = QueryParamsTests.Raw(("maxPrice", "cheap")) },
            new ListRequest { Params = QueryParamsTests.Raw(("maxPrice", "cheap")), Filters = ["sku:eq:x"] },
        })
        {
            var r = Resolve(Cheap, request);
            Assert.False(r.IsValid);
            Assert.DoesNotContain(r.Errors, e => e.Parameter.StartsWith("p.", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void Shape_errors_join_the_other_request_errors_and_hide_value_errors()
    {
        var r = Resolve(OfBrand, new ListRequest(Page: "0") { Params = QueryParamsTests.Raw(("nope", "1"), ("brand", "x")) });
        Assert.Equal([("page", "invalid"), ("p.nope", "unknownParam")], r.Errors.Select(e => (e.Parameter, e.Code)));
        var repeated = Resolve(Cheap, new ListRequest { Params = QueryParamsTests.Raw(("maxPrice", "1"), ("maxPrice", "2")) });
        Assert.Equal([("p.maxPrice", "paramRepeated")], repeated.Errors.Select(e => (e.Parameter, e.Code)));
    }

    [Fact]
    public void A_query_without_parameters_refuses_any_p_value()
    {
        var r = Resolve(Plain, R(("x", "1")));
        var e = Assert.Single(r.Errors);
        Assert.Equal(("p.x", "unknownParam", "Unknown parameter 'x' of query Plain. The query has no parameters."), (e.Parameter, e.Code, e.Message));
        Assert.Empty(new ListRequest().Params);
    }

    [Fact]
    public void A_value_the_field_cannot_store_is_a_paramInvalid_not_an_exception()
    {
        var r = QueryResolver.NamedQuery(Model, Cheap, R(("maxPrice", "1")), new ThrowingConverter());
        var e = Assert.Single(r.Errors);
        Assert.Equal(("p.maxPrice", "paramInvalid", "Max price needs a number such as 12.50."), (e.Parameter, e.Code, e.Message));
    }

    private sealed class ThrowingConverter : IValueConverter
    {
        public object? ToDb(FieldDef field, object? value) => field.Name == "price" ? throw new ValueConversionException("too many places") : value;
        public object? FromDb(FieldDef field, object? stored) => stored;
    }

    private static string Describe(ResolvedQuery q) => string.Join(" | ", q.Table, q.RootAlias,
        string.Join(",", q.Select.Select(f => $"{f.TableAlias}.{f.Column}:{f.OutputName}")), string.Join(",", q.Joins),
        string.Join(",", ((RAll)q.Where!).Items.Select(i => ((RCompare)i).Field.Column)),
        string.Join(",", q.OrderBy.Select(s => $"{s.Field.TableAlias}.{s.Field.Column}:{s.Descending}")), q.Limit, q.Offset);
}
