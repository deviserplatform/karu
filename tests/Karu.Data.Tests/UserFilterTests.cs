using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Metamodel;

namespace Karu.Data.Tests;

/// <summary>data-api "User filter parameters" and "User filters allow-list": parsing and resolver wiring (design D7).</summary>
public class UserFilterTests
{
    private static FieldDef F(string entity, string name, FieldType type, bool required = false, IReadOnlyList<string>? values = null) =>
        new(name, type, Naming.Column(name), Label.ForField("catalogue", entity, name), required: required,
            enumValues: values, precision: 12, scale: 2);

    private static FieldDef Ref(string entity, string name, string target, bool required = false) =>
        new(name, FieldType.Ref, Naming.ReferenceColumn(name), Label.ForField("catalogue", entity, name), required: required,
            target: new ReferenceTarget("Catalogue." + target, Naming.Table("catalogue", target)));

    private static readonly EntityDef Brand = new("catalogue", "Brand", [F("Brand", "name", FieldType.String, required: true)]);
    private static readonly EntityDef Category = new("catalogue", "Category",
        [F("Category", "name", FieldType.String, required: true), Ref("Category", "parent", "Category")]);
    private static readonly EntityDef Product = new("catalogue", "Product",
    [
        F("Product", "sku", FieldType.String, required: true),
        F("Product", "name", FieldType.String, required: true),
        Ref("Product", "brand", "Brand", required: true),
        Ref("Product", "category", "Category"),
        F("Product", "price", FieldType.Decimal),
        F("Product", "status", FieldType.Enum, required: true, values: ["Draft", "Active", "Discontinued"]),
        F("Product", "placedAt", FieldType.DateTime),
        F("Product", "releasedOn", FieldType.Date),
        F("Product", "warrantyMonths", FieldType.Int),
        F("Product", "featured", FieldType.Bool),
        F("Product", "note", FieldType.String),
    ]);

    private static readonly QueryDef Active = new("ActiveProducts", "catalogue", "Catalogue.Product",
        ["sku", "name", "brand.name", "price", "status"], new CondCompare("status", CondOp.Eq, "Active"), [new OrderDef("name")]);

    private static readonly AppModel Model = new("t", "T",
        [new FeatureDef("catalogue", "Catalogue", [Brand, Category, Product], [Active])],
        new DataSourceDef("default", "sqlite", null));

    private static readonly string[] Allowed =
        ["sku", "name", "brand", "category", "category.parent", "price", "status", "placedAt", "releasedOn", "warrantyMonths", "featured", "note"];

    private static UserFilterResult Parse(params string[] filters) => UserFilters.Parse(Model, Product, filters, Allowed);

    private static CondCompare One(string filter)
    {
        var r = Parse(filter);
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        return Assert.Single(r.Conditions);
    }

    private static QueryError Error(string filter, IReadOnlyList<string>? allowed = null, bool useDefault = true)
    {
        var r = UserFilters.Parse(Model, Product, [filter], useDefault ? Allowed : allowed);
        Assert.Empty(r.Conditions);
        var e = Assert.Single(r.Errors);
        Assert.Equal("f", e.Parameter);
        return e;
    }

    [Theory]
    [InlineData("sku")]
    [InlineData("sku:eq")]
    [InlineData("")]
    public void Fewer_than_three_parts_is_filterSyntax(string filter)
    {
        var e = Error(filter);
        Assert.Equal("filterSyntax", e.Code);
        Assert.Equal($"Filter '{filter}' must be <path>:<op>:<value>.", e.Message);
    }

    [Fact]
    public void Path_not_allowed_lists_the_allowed_paths()
    {
        var e = Error("price:lt:100", ["sku", "name", "brand", "category", "status"], useDefault: false);
        Assert.Equal("filterNotAllowed", e.Code);
        Assert.Equal("Filter 'price' is not allowed; allowed filters: sku, name, brand, category, status.", e.Message);
    }

    [Theory]
    [InlineData("sku:eq:x")]
    [InlineData("nothing:eq:x")]
    public void AllowedFilters_null_rejects_any_filter(string filter)
    {
        var e = Error(filter, null, useDefault: false);
        Assert.Equal("filterNotAllowed", e.Code);
        Assert.EndsWith("is not allowed: this list offers no filters.", e.Message);
    }

    [Fact]
    public void Op_the_type_does_not_offer_lists_the_ops()
    {
        var e = Error("status:contains:Act");
        Assert.Equal("filterOp", e.Code);
        Assert.Equal("Filter 'status' does not offer 'contains'; offered ops: eq, ne.", e.Message);
        Assert.Equal("filterOp", Error("sku:EQ:x").Code);
        Assert.Equal("filterOp", Error("brand:in:3").Code);
        Assert.Equal("filterOp", Error("brand:isNull:true").Code); // required reference: no isNull
    }

    [Theory]
    [InlineData("status:eq:Toys", "Filter 'status:eq' needs one of Draft, Active, Discontinued; got 'Toys'.")]
    [InlineData("brand:eq:x", "Filter 'brand:eq' needs a record id, a whole number of 1 or more; got 'x'.")]
    [InlineData("brand:eq:0", "Filter 'brand:eq' needs a record id, a whole number of 1 or more; got '0'.")]
    [InlineData("brand:eq:-3", "Filter 'brand:eq' needs a record id, a whole number of 1 or more; got '-3'.")]
    [InlineData("category:isNull:yes", "Filter 'category:isNull' needs true or false; got 'yes'.")]
    [InlineData("featured:eq:1", "Filter 'featured:eq' needs true or false; got '1'.")]
    [InlineData("warrantyMonths:gt:1.5", "Filter 'warrantyMonths:gt' needs a whole number; got '1.5'.")]
    [InlineData("warrantyMonths:gt:99999999999", "Filter 'warrantyMonths:gt' needs a whole number; got '99999999999'.")]
    [InlineData("price:ge:1,299", "Filter 'price:ge' needs a decimal number such as 1299.00, with at most 2 decimal places and 10 integer digits; got '1,299'.")]
    [InlineData("price:ge:1.999", "Filter 'price:ge' needs a decimal number such as 1299.00, with at most 2 decimal places and 10 integer digits; got '1.999'.")]
    [InlineData("releasedOn:lt:01.10.2026", "Filter 'releasedOn:lt' needs a date yyyy-MM-dd; got '01.10.2026'.")]
    [InlineData("placedAt:ge:2026-10-01T09:00:00", "Filter 'placedAt:ge' needs an ISO 8601 date-time with Z or an offset, such as 2026-10-01T09:00:00Z; got '2026-10-01T09:00:00'.")]
    public void Value_of_the_wrong_type_is_filterValue_naming_the_filter_and_the_expected_values(string filter, string message)
    {
        var e = Error(filter);
        Assert.Equal("filterValue", e.Code);
        Assert.Equal(message, e.Message);
    }

    [Fact]
    public void Datetime_value_with_colons_is_split_at_the_first_two_colons_and_read_as_utc()
    {
        var c = One("placedAt:ge:2026-10-01T09:00:00Z");
        Assert.Equal(("placedAt", CondOp.Ge), (c.Path, c.Op));
        var value = Assert.IsType<DateTime>(c.Value);
        Assert.Equal(new DateTime(2026, 10, 1, 9, 0, 0, DateTimeKind.Utc), value);
        Assert.Equal(DateTimeKind.Utc, value.Kind);
        Assert.Equal(new DateTime(2026, 10, 1, 7, 0, 0, 500, DateTimeKind.Utc), One("placedAt:lt:2026-10-01T09:00:00.500+02:00").Value);
    }

    [Fact]
    public void Text_value_keeps_further_colons()
    {
        var c = One("note:contains:a:b:c");
        Assert.Equal(("note", CondOp.Contains, (object?)"a:b:c"), (c.Path, c.Op, c.Value));
        Assert.Equal("", One("sku:eq:").Value);
    }

    [Fact]
    public void Reference_value_is_the_id()
    {
        var c = One("brand:eq:3");
        Assert.Equal(("brand", CondOp.Eq, (object?)3L), (c.Path, c.Op, c.Value));
        Assert.Equal(7L, One("category.parent:eq:7").Value);
    }

    [Fact]
    public void IsNull_takes_true_or_false()
    {
        var t = One("category:isNull:true");
        Assert.Equal(("category", CondOp.IsNull, (object?)true), (t.Path, t.Op, t.Value));
        Assert.Equal(false, One("note:isNull:false").Value);
    }

    [Fact]
    public void Values_are_typed_like_query_conditions()
    {
        Assert.Equal(1299.00m, One("price:ge:1299.00").Value);
        Assert.Equal(-5m, One("price:gt:-5").Value);
        Assert.Equal("Active", One("status:ne:Active").Value);
        Assert.Equal(12L, One("warrantyMonths:le:12").Value);
        Assert.Equal(true, One("featured:eq:true").Value);
        Assert.Equal(new DateOnly(2026, 10, 1), One("releasedOn:eq:2026-10-01").Value);
    }

    [Fact]
    public void Each_invalid_filter_gives_one_error_in_order()
    {
        var r = Parse("sku:startsWith:tv", "price:lt", "status:eq:Toys", "nope:eq:1");
        Assert.Equal(["filterSyntax", "filterValue", "filterNotAllowed"], r.Errors.Select(e => e.Code));
        Assert.Single(r.Conditions);
    }

    private sealed class IdentityConverter : IValueConverter
    {
        public object? ToDb(FieldDef field, object? value) => value;
        public object? FromDb(FieldDef field, object? stored) => stored;
    }

    private static QueryResolution Named(params string[] filters) =>
        QueryResolver.NamedQuery(Model, Active, new ListRequest { Filters = filters, AllowedFilters = Allowed }, new IdentityConverter());

    [Fact]
    public void Filters_are_anded_after_where_with_the_live_filter_first()
    {
        var q = Named("sku:startsWith:tv", "brand:eq:3").Query!;
        QueryResolverTests.AssertLiveFirst(q);
        var top = Assert.IsType<RAll>(q.Where);
        Assert.Equal(2, top.Items.Count);
        var rest = Assert.IsType<RAll>(top.Items[1]);
        Assert.Collection(rest.Items,
            w => Assert.Equal(("status", Op.Eq, (object?)"Active"), Tuple(w)),
            f => Assert.Equal(("sku", Op.StartsWith, (object?)"tv%"), Tuple(f)),
            f => Assert.Equal(("brand", Op.Eq, (object?)3L), Tuple(f)));
    }

    [Fact]
    public void Reference_eq_compares_the_foreign_key_column_with_the_id()
    {
        var q = Named("brand:eq:3", "category.parent:eq:7").Query!;
        var rest = Assert.IsType<RAll>(Assert.IsType<RAll>(q.Where).Items[1]);
        var brand = Assert.IsType<RCompare>(rest.Items[1]);
        Assert.Equal(("t0", "brand_id", Op.Eq, (object?)3L), (brand.Field.TableAlias, brand.Field.Column, brand.Op, brand.Value));
        var parent = Assert.IsType<RCompare>(rest.Items[2]);
        Assert.Equal(("j_category", "parent_id", Op.Eq, (object?)7L), (parent.Field.TableAlias, parent.Field.Column, parent.Op, parent.Value));
        Assert.Contains(q.Joins, j => j.Alias == "j_category" && j.ForeignKeyColumn == "category_id");
    }

    [Fact]
    public void No_filters_leave_the_query_unchanged()
    {
        var plain = QueryResolver.NamedQuery(Model, Active, new ListRequest(), new IdentityConverter()).Query!;
        var top = Assert.IsType<RAll>(plain.Where);
        Assert.IsType<RCompare>(top.Items[1]);
    }

    [Fact]
    public void Filter_errors_join_the_other_parameter_errors()
    {
        var r = QueryResolver.NamedQuery(Model, Active,
            new ListRequest(Page: "0") { Filters = ["status:contains:x"], AllowedFilters = Allowed }, new IdentityConverter());
        Assert.False(r.IsValid);
        Assert.Null(r.Query);
        Assert.Equal([("page", "invalid"), ("f", "filterOp")], r.Errors.Select(e => (e.Parameter, e.Code)));
    }

    [Fact]
    public void Filters_without_an_allow_list_are_rejected_by_the_resolver()
    {
        var r = QueryResolver.NamedQuery(Model, Active, new ListRequest { Filters = ["sku:eq:x"] }, new IdentityConverter());
        Assert.Equal(("f", "filterNotAllowed"), (r.Errors.Single().Parameter, r.Errors.Single().Code));
    }

    private static (string, Op, object?) Tuple(RCondition c)
    {
        var cmp = Assert.IsType<RCompare>(c);
        return (cmp.Field.Path, cmp.Op, cmp.Value);
    }
}
