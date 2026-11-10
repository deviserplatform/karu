using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Metamodel;

namespace Karu.Data.Tests;

/// <summary>Value-object part paths in <see cref="QueryResolver"/> and <see cref="UserFilters"/> (add-children-and-value-objects
/// group 7, design D8) on a code-built model: a Customer with TWO value fields of the same value object (billing and
/// shipping, so the part name <c>city</c> repeats) and an Order that references it.</summary>
public class ValueObjectQueryTests
{
    private static FieldDef P(string name, bool required, FieldType type = FieldType.String, IReadOnlyList<string>? values = null) =>
        new(name, type, Naming.Column(name), Label.ForField("customers", "Address", name), required: required, enumValues: values);

    private static readonly ValueObjectDef Address = new("customers", "Address",
    [
        P("line1", true), P("city", true), P("country", true),
        P("kind", false, FieldType.Enum, ["Home", "Office"]),
    ]);

    private static FieldDef Value(string name, bool required) =>
        FieldDef.ForValue(name, Label.ForField("customers", "Customer", name), Address, required);

    private static readonly EntityDef Customer = new("customers", "Customer",
    [
        new FieldDef("name", FieldType.String, "name", Label.ForField("customers", "Customer", "name"), required: true),
        Value("billing", required: true),
        Value("shipping", required: false),
    ]);

    private static readonly EntityDef Order = new("customers", "Order",
    [
        new FieldDef("reference", FieldType.String, "reference", Label.ForField("customers", "Order", "reference"), required: true),
        new FieldDef("customer", FieldType.Ref, Naming.ReferenceColumn("customer"), Label.ForField("customers", "Order", "customer"),
            required: true, target: new ReferenceTarget("Customers.Customer", Naming.Table("customers", "Customer"))),
    ]);

    private static readonly QueryDef ByCity = new("CustomersByCity", "customers", "Customers.Customer",
        ["name", "billing.city", "shipping.city"], null, [new OrderDef("billing.city"), new OrderDef("shipping.city", true)]);

    private static readonly QueryDef OrdersByCity = new("OrdersByCity", "customers", "Customers.Order",
        ["reference", "customer.name", "customer.billing.city", "customer.shipping.city"],
        new CondCompare("customer.shipping.country", CondOp.Eq, "DE"), [new OrderDef("customer.billing.city")]);

    private static readonly AppModel Model = new("t", "T",
        [new FeatureDef("customers", "Customers", [Customer, Order], [ByCity, OrdersByCity])],
        new DataSourceDef("default", "sqlite", null));

    private sealed class IdentityConverter : IValueConverter
    {
        public object? ToDb(FieldDef field, object? value) => value;
        public object? FromDb(FieldDef field, object? stored) => stored;
    }

    private static readonly string[] Allowed = ["billing.city", "shipping.city", "billing.country", "billing.kind", "shipping.kind"];

    private static ResolvedQuery Named(QueryDef query, ListRequest? request = null) =>
        QueryResolver.NamedQuery(Model, query, request ?? new ListRequest(), new IdentityConverter()).Query!;

    [Fact]
    public void Select_and_order_by_parts_resolve_to_the_part_column_with_the_path_as_alias()
    {
        var q = Named(ByCity);
        Assert.Equal(["id", "name", "billing.city", "shipping.city"], q.Select.Select(s => s.Path));
        var billing = q.Select[2];
        var shipping = q.Select[3];
        Assert.Equal(("t0", "billing_city", "city"), (billing.TableAlias, billing.Column, billing.Field.Name));
        // The part name repeats; the column does not.
        Assert.Equal(("t0", "shipping_city", "city"), (shipping.TableAlias, shipping.Column, shipping.Field.Name));
        Assert.Collection(q.OrderBy,
            s => Assert.Equal(("billing.city", "billing_city", false), (s.Field.Path, s.Field.Column, s.Descending)),
            s => Assert.Equal(("shipping.city", "shipping_city", true), (s.Field.Path, s.Field.Column, s.Descending)),
            s => Assert.Equal("id", s.Field.Path));
        Assert.Empty(q.Joins);
    }

    [Fact]
    public void A_part_after_a_reference_joins_the_target_and_uses_its_part_column()
    {
        var q = Named(OrdersByCity);
        var join = Assert.Single(q.Joins);
        Assert.Equal(("j_customer", "customers_customer", "t0", "customer_id"), (join.Alias, join.Table, join.ParentAlias, join.ForeignKeyColumn));
        var city = q.Select.Single(s => s.Path == "customer.billing.city");
        Assert.Equal(("j_customer", "billing_city"), (city.TableAlias, city.Column));
        var shipping = q.Select.Single(s => s.Path == "customer.shipping.city");
        Assert.Equal(("j_customer", "shipping_city"), (shipping.TableAlias, shipping.Column));
    }

    [Fact]
    public void Where_on_a_part_compares_the_part_column_with_a_converted_value()
    {
        var q = Named(OrdersByCity);
        var top = Assert.IsType<RAll>(q.Where);
        var cmp = Assert.IsType<RCompare>(top.Items[1]);
        Assert.Equal(("customer.shipping.country", "shipping_country", Op.Eq, "DE"), (cmp.Field.Path, cmp.Field.Column, cmp.Op, cmp.Value));
    }

    [Fact]
    public void Sort_parameter_is_a_selected_part_path()
    {
        var q = Named(ByCity, new ListRequest(Sort: "shipping.city", Dir: "desc"));
        Assert.Equal(("shipping.city", "shipping_city", true), (q.OrderBy[0].Field.Path, q.OrderBy[0].Field.Column, q.OrderBy[0].Descending));
        var bad = QueryResolver.NamedQuery(Model, ByCity, new ListRequest(Sort: "billing"), new IdentityConverter());
        Assert.Equal("notSelectable", Assert.Single(bad.Errors).Code);
    }

    [Fact]
    public void Entity_list_sorts_by_a_part_and_refuses_a_whole_value_field()
    {
        var q = QueryResolver.ListQuery(Customer, new ListRequest(Sort: "shipping.city", Dir: "desc")).Query!;
        Assert.Equal(("shipping.city", "shipping_city", true), (q.OrderBy[0].Field.Path, q.OrderBy[0].Field.Column, q.OrderBy[0].Descending));
        Assert.Equal("id", q.OrderBy[1].Field.Path);
        // group 4's columns are unchanged: one per part, path billing.city.
        Assert.Contains(q.Select, s => s is { Path: "billing.city", Column: "billing_city" });
        Assert.Contains(q.Select, s => s is { Path: "shipping.city", Column: "shipping_city" });

        var whole = QueryResolver.ListQuery(Customer, new ListRequest(Sort: "billing"));
        Assert.Equal("unknownField", Assert.Single(whole.Errors).Code);
        var unknownPart = QueryResolver.ListQuery(Customer, new ListRequest(Sort: "billing.town"));
        Assert.Equal("unknownField", Assert.Single(unknownPart.Errors).Code);
    }

    [Fact]
    public void User_filter_on_a_part_is_typed_by_the_part_and_hits_its_own_column()
    {
        var r = UserFilters.Parse(Model, Customer, ["billing.city:startsWith:Ber", "shipping.city:eq:Rome", "billing.kind:eq:Office"], Allowed);
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        Assert.Equal([("billing.city", CondOp.StartsWith, "Ber"), ("shipping.city", CondOp.Eq, "Rome"), ("billing.kind", CondOp.Eq, "Office")],
            r.Conditions.Select(c => (c.Path, c.Op, (string)c.Value!)));

        var q = Named(ByCity, new ListRequest { Filters = ["billing.city:eq:Berlin", "shipping.city:isNull:true"], AllowedFilters = Allowed });
        var rest = Assert.IsType<RAll>(Assert.IsType<RAll>(q.Where).Items[1]);
        Assert.Collection(rest.Items,
            f => Assert.Equal(("billing_city", Op.Eq, (object?)"Berlin"), ((RCompare)f).Pair()),
            f => Assert.Equal(("shipping_city", Op.IsNull, (object?)true), ((RCompare)f).Pair()));
    }

    [Fact]
    public void Part_filters_follow_the_ops_of_the_part_and_the_requiredness_of_field_and_part()
    {
        // billing is required and city is required: no isNull; shipping is optional, so even a required part offers it.
        var required = UserFilters.Parse(Model, Customer, ["billing.city:isNull:true"], Allowed);
        Assert.Equal("filterOp", Assert.Single(required.Errors).Code);
        Assert.True(UserFilters.Parse(Model, Customer, ["shipping.city:isNull:true"], Allowed).IsValid);
        Assert.True(UserFilters.Parse(Model, Customer, ["billing.kind:isNull:false"], Allowed).IsValid);
        var enumOp = UserFilters.Parse(Model, Customer, ["billing.kind:contains:Hom"], Allowed);
        Assert.Equal("filterOp", Assert.Single(enumOp.Errors).Code);
        var badEnum = UserFilters.Parse(Model, Customer, ["billing.kind:eq:Castle"], Allowed);
        Assert.Equal("filterValue", Assert.Single(badEnum.Errors).Code);

        Assert.Equal(["contains", "startsWith", "eq", "ne"], FilterOps.For(Customer.Field("billing")!.Part("city")!));
        Assert.Equal(["contains", "startsWith", "eq", "ne", "isNull"], FilterOps.For(Customer.Field("shipping")!.Part("city")!));
        Assert.Empty(FilterOps.For(Customer.Field("billing")!));
    }

    [Fact]
    public void Only_listed_part_paths_are_allowed_and_a_whole_value_field_never_is()
    {
        var other = UserFilters.Parse(Model, Customer, ["billing.line1:eq:x"], Allowed);
        Assert.Equal("filterNotAllowed", Assert.Single(other.Errors).Code);
        var whole = UserFilters.Parse(Model, Customer, ["billing:eq:x"], Allowed);
        Assert.Equal("filterNotAllowed", Assert.Single(whole.Errors).Code);
    }

    [Fact]
    public void A_view_on_a_part_resolves_like_where_and_sits_between_where_and_the_filters()
    {
        var view = new CondAll([new CondCompare("billing.country", CondOp.In, new object[] { "DE", "AT" }),
            new CondCompare("shipping.city", CondOp.IsNull, true)]);
        var q = Named(ByCity, new ListRequest { View = view, Filters = ["billing.city:eq:Berlin"], AllowedFilters = Allowed });
        var rest = Assert.IsType<RAll>(Assert.IsType<RAll>(q.Where).Items[1]);
        Assert.Collection(rest.Items,
            v =>
            {
                var all = Assert.IsType<RAll>(v);
                Assert.Equal(("billing_country", Op.In), (((RCompare)all.Items[0]).Field.Column, ((RCompare)all.Items[0]).Op));
                Assert.Equal(("shipping_city", Op.IsNull), (((RCompare)all.Items[1]).Field.Column, ((RCompare)all.Items[1]).Op));
            },
            f => Assert.Equal("billing_city", ((RCompare)f).Field.Column));
    }

    [Fact]
    public void Matching_resolves_part_conditions()
    {
        var q = QueryResolver.Matching(Model, Customer, [1, 2], new CondCompare("shipping.country", CondOp.Eq, "DE"), new IdentityConverter());
        var cmp = Assert.IsType<RCompare>(Assert.IsType<RAll>(Assert.IsType<RAll>(q.Where).Items[1]).Items[1]);
        Assert.Equal("shipping_country", cmp.Field.Column);
    }

    [Theory]
    [InlineData("billing")]
    [InlineData("billing.town")]
    [InlineData("billing.city.x")]
    public void An_invalid_path_in_a_validated_model_is_a_bug_and_throws(string path)
    {
        var query = ByCity with { Select = [path] };
        Assert.Throws<InvalidOperationException>(() => QueryResolver.NamedQuery(Model, query, new ListRequest(), new IdentityConverter()));
    }
}

internal static class RCompareExtensions
{
    public static (string Column, Op Op, object? Value) Pair(this RCompare c) => (c.Field.Column, c.Op, c.Value);
}
