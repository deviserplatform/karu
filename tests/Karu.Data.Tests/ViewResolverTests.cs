using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Metamodel;

namespace Karu.Data.Tests;

/// <summary>add-views design D7: <see cref="ListRequest.View"/> in <see cref="QueryResolver.NamedQuery"/>, on a
/// code-built model. The order is Live(All(where, view, f1, f2, ...)).</summary>
public class ViewResolverTests
{
    private static FieldDef F(string entity, string name, FieldType type, bool required = false, IReadOnlyList<string>? values = null) =>
        new(name, type, Naming.Column(name), Label.ForField("catalogue", entity, name), required: required,
            enumValues: values, precision: 12, scale: 2);

    private static FieldDef Ref(string entity, string name, string target, bool required = false) =>
        new(name, FieldType.Ref, Naming.ReferenceColumn(name), Label.ForField("catalogue", entity, name), required: required,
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
        ["sku", "name", "price", "status"], new CondCompare("price", CondOp.Ge, 1m), [new OrderDef("name")]);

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

    private static ResolvedQuery Resolve(QueryDef query, ConditionDef? view, params string[] filters)
    {
        var r = QueryResolver.NamedQuery(Model, query,
            new ListRequest { View = view, Filters = filters, AllowedFilters = Allowed }, new IdentityConverter());
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        return r.Query!;
    }

    private static (string, Op, object?) Tuple(RCondition c)
    {
        var cmp = Assert.IsType<RCompare>(c);
        return (cmp.Field.Path, cmp.Op, cmp.Value);
    }

    [Fact]
    public void Live_rule_first_then_where_then_view_then_filters()
    {
        var q = Resolve(Active, new CondCompare("status", CondOp.Eq, "Draft"), "sku:startsWith:tv", "name:eq:x");
        QueryResolverTests.AssertLiveFirst(q);
        var top = Assert.IsType<RAll>(q.Where);
        Assert.Equal(2, top.Items.Count);
        var rest = Assert.IsType<RAll>(top.Items[1]);
        Assert.Collection(rest.Items,
            w => Assert.Equal(("price", Op.Ge, (object?)1m), Tuple(w)),
            v => Assert.Equal(("status", Op.Eq, (object?)"Draft"), Tuple(v)),
            f => Assert.Equal(("sku", Op.StartsWith, (object?)"tv%"), Tuple(f)),
            f => Assert.Equal(("name", Op.Eq, (object?)"x"), Tuple(f)));
    }

    [Fact]
    public void Combined_view_stays_one_item_between_where_and_the_filters()
    {
        var view = new CondAll([
            new CondCompare("status", CondOp.In, new object[] { "Draft", "Active" }),
            new CondNot(new CondCompare("name", CondOp.Contains, "x")),
        ]);
        var q = Resolve(Active, view, "sku:eq:A");
        var rest = Assert.IsType<RAll>(Assert.IsType<RAll>(q.Where).Items[1]);
        Assert.Equal(3, rest.Items.Count);
        Assert.Equal(("price", Op.Ge, (object?)1m), Tuple(rest.Items[0]));
        var v = Assert.IsType<RAll>(rest.Items[1]);
        var inList = Assert.IsType<RCompare>(v.Items[0]);
        Assert.Equal(("status", Op.In), (inList.Field.Path, inList.Op));
        Assert.Equal(["Draft", "Active"], Assert.IsAssignableFrom<IEnumerable<object?>>(inList.Value));
        var not = Assert.IsType<RNot>(v.Items[1]);
        Assert.Equal(("name", Op.Contains, (object?)"%x%"), Tuple(not.Inner));
        Assert.Equal(("sku", Op.Eq, (object?)"A"), Tuple(rest.Items[2]));
    }

    [Fact]
    public void View_without_where_or_filters_follows_the_live_rule_directly()
    {
        var q = Resolve(All, new CondCompare("status", CondOp.Eq, "Draft"));
        QueryResolverTests.AssertLiveFirst(q);
        var top = Assert.IsType<RAll>(q.Where);
        Assert.Equal(("status", Op.Eq, (object?)"Draft"), Tuple(top.Items[1]));
    }

    [Fact]
    public void Null_view_resolves_exactly_as_without_one()
    {
        foreach (var query in new[] { Active, All })
        {
            var without = QueryResolver.NamedQuery(Model, query,
                new ListRequest(Page: "2", Size: "5") { Filters = ["sku:startsWith:tv"], AllowedFilters = Allowed }, new IdentityConverter());
            var withNull = QueryResolver.NamedQuery(Model, query,
                new ListRequest(Page: "2", Size: "5") { View = null, Filters = ["sku:startsWith:tv"], AllowedFilters = Allowed }, new IdentityConverter());
            Assert.Equal(Describe(without.Query!), Describe(withNull.Query!));
            Assert.Equal((without.Page, without.Size), (withNull.Page, withNull.Size));
        }
        Assert.Null(new ListRequest().View);
    }

    [Fact]
    public void View_on_a_reference_path_adds_the_join()
    {
        Assert.Empty(Resolve(All, null).Joins);
        var q = Resolve(All, new CondCompare("brand.name", CondOp.StartsWith, "Lu"));
        var join = Assert.Single(q.Joins);
        Assert.Equal(("j_brand", "catalogue_brand", "t0", "brand_id", "id"),
            (join.Alias, join.Table, join.ParentAlias, join.ForeignKeyColumn, join.TargetIdColumn));
        var cmp = Assert.IsType<RCompare>(Assert.IsType<RAll>(q.Where).Items[1]);
        Assert.Equal(("j_brand", "name", Op.StartsWith, (object?)"Lu%"), (cmp.Field.TableAlias, cmp.Field.Column, cmp.Op, cmp.Value));
    }

    [Fact]
    public void View_and_filter_on_the_same_reference_share_one_join()
    {
        var q = Resolve(All, new CondCompare("brand.name", CondOp.StartsWith, "Lu"), "brand.name:contains:m");
        Assert.Single(q.Joins);
    }

    [Fact]
    public void View_is_not_applied_when_a_parameter_is_invalid()
    {
        var r = QueryResolver.NamedQuery(Model, All,
            new ListRequest(Page: "0") { View = new CondCompare("status", CondOp.Eq, "Draft") }, new IdentityConverter());
        Assert.False(r.IsValid);
        Assert.Null(r.Query);
        Assert.Equal(("page", "invalid"), (r.Errors.Single().Parameter, r.Errors.Single().Code));
    }

    /// <summary>A structural fingerprint of a resolved query (records compare lists by reference).</summary>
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
