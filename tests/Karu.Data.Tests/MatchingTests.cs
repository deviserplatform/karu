using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Metamodel;

namespace Karu.Data.Tests;

/// <summary>QueryResolver.Matching and ReferencedBy (design D9), on a code-built catalogue.</summary>
public class MatchingTests
{
    private static FieldDef F(string entity, string name, FieldType type, IReadOnlyList<string>? values = null) =>
        new(name, type, Naming.Column(name), Label.ForField("catalogue", entity, name), enumValues: values);

    private static FieldDef Ref(string entity, string name, string target) =>
        new(name, FieldType.Ref, Naming.ReferenceColumn(name), Label.ForField("catalogue", entity, name),
            target: new ReferenceTarget("Catalogue." + target, Naming.Table("catalogue", target)));

    private static readonly EntityDef Brand = new("catalogue", "Brand", [F("Brand", "name", FieldType.String)]);
    private static readonly EntityDef Category = new("catalogue", "Category",
        [F("Category", "name", FieldType.String), Ref("Category", "parent", "Category")]);
    private static readonly EntityDef Product = new("catalogue", "Product",
    [
        F("Product", "sku", FieldType.String),
        Ref("Product", "brand", "Brand"),
        Ref("Product", "category", "Category"),
        F("Product", "status", FieldType.Enum, ["Draft", "Active", "Discontinued"]),
    ]);

    private static readonly AppModel Model = new("backoffice", "Back office",
        [new FeatureDef("catalogue", "Catalogue", [Brand, Category, Product], [])], new DataSourceDef("default", "sqlite", null));

    /// <summary>Marks converted values, so tests see that conversion ran.</summary>
    private sealed class TaggingConverter : IValueConverter
    {
        public object? ToDb(FieldDef field, object? value) => value is string s ? "db:" + s : value;
        public object? FromDb(FieldDef field, object? stored) => stored;
    }

    private static ResolvedQuery Match(IReadOnlyList<long> ids, ConditionDef? condition) =>
        QueryResolver.Matching(Model, Product, ids, condition, new TaggingConverter());

    private static void AssertLive(RCondition c)
    {
        var live = Assert.IsType<RCompare>(c);
        Assert.Equal(("t0", "deleted_at", Op.IsNull, (object?)true), (live.Field.TableAlias, live.Field.Column, live.Op, live.Value));
    }

    [Fact]
    public void Selects_only_the_root_id()
    {
        var q = Match([7, 8], new CondCompare("brand.name", CondOp.Eq, "Lumina"));
        var only = Assert.Single(q.Select);
        Assert.Equal(("id", "t0", "id", "c0"), (only.Path, only.TableAlias, only.Column, only.OutputName));
        Assert.Equal("catalogue_product", q.Table);
        Assert.Null(q.Limit);
        Assert.Null(q.Offset);
        var sort = Assert.Single(q.OrderBy);
        Assert.Equal(("t0", "id", false), (sort.Field.TableAlias, sort.Field.Column, sort.Descending));
    }

    [Fact]
    public void Live_first_then_id_in_then_the_condition()
    {
        var q = Match([7, 8, 9], new CondCompare("status", CondOp.In, new[] { "Draft", "Active" }));
        var top = Assert.IsType<RAll>(q.Where);
        Assert.Equal(2, top.Items.Count);
        AssertLive(top.Items[0]);
        var rest = Assert.IsType<RAll>(top.Items[1]);
        Assert.Collection(rest.Items,
            i =>
            {
                var c = Assert.IsType<RCompare>(i);
                Assert.Equal(("t0", "id", Op.In), (c.Field.TableAlias, c.Field.Column, c.Op));
                Assert.Equal([7L, 8L, 9L], ((IEnumerable<object?>)c.Value!).Cast<long>());
            },
            i =>
            {
                var c = Assert.IsType<RCompare>(i);
                Assert.Equal(("t0", "status", Op.In), (c.Field.TableAlias, c.Field.Column, c.Op));
                Assert.Equal(["db:Draft", "db:Active"], ((IEnumerable<object?>)c.Value!).Cast<string>());
            });
        Assert.Empty(q.Joins);
    }

    [Fact]
    public void No_condition_is_live_and_id_in_only()
    {
        var q = Match([3], null);
        var top = Assert.IsType<RAll>(q.Where);
        Assert.Equal(2, top.Items.Count);
        AssertLive(top.Items[0]);
        var ids = Assert.IsType<RCompare>(top.Items[1]);
        Assert.Equal((Op.In, "id"), (ids.Op, ids.Field.Column));
    }

    [Fact]
    public void Reference_paths_add_joins_and_keep_not_and_any()
    {
        var condition = new CondAll(
        [
            new CondCompare("brand.name", CondOp.StartsWith, "Lum"),
            new CondNot(new CondCompare("category.parent.name", CondOp.Eq, "Old")),
        ]);
        var q = Match([1], condition);
        Assert.Equal(
        [
            new ResolvedJoin("j_brand", "catalogue_brand", "t0", "brand_id", "id"),
            new ResolvedJoin("j_category", "catalogue_category", "t0", "category_id", "id"),
            new ResolvedJoin("j_category_parent", "catalogue_category", "j_category", "parent_id", "id"),
        ], q.Joins);
        var rest = Assert.IsType<RAll>(Assert.IsType<RAll>(q.Where).Items[1]);
        var all = Assert.IsType<RAll>(rest.Items[1]);
        var starts = Assert.IsType<RCompare>(all.Items[0]);
        Assert.Equal(("j_brand", Op.StartsWith, (object?)"db:Lum%"), (starts.Field.TableAlias, starts.Op, starts.Value));
        var not = Assert.IsType<RNot>(all.Items[1]);
        Assert.Equal("j_category_parent", Assert.IsType<RCompare>(not.Inner).Field.TableAlias);
    }

    [Fact]
    public void Referenced_by_counts_live_rows_with_the_foreign_key()
    {
        var q = QueryResolver.ReferencedBy(Product, Product.Field("brand")!, 3);
        Assert.Equal("catalogue_product", q.Table);
        Assert.Equal("id", Assert.Single(q.Select).Path);
        Assert.Empty(q.Joins);
        var top = Assert.IsType<RAll>(q.Where);
        Assert.Equal(2, top.Items.Count);
        AssertLive(top.Items[0]);
        var fk = Assert.IsType<RCompare>(top.Items[1]);
        Assert.Equal(("t0", "brand_id", Op.Eq, (object?)3L), (fk.Field.TableAlias, fk.Field.Column, fk.Op, fk.Value));
    }

    [Fact]
    public void A_self_reference_excludes_its_own_id()
    {
        var q = QueryResolver.ReferencedBy(Category, Category.Field("parent")!, 5);
        var top = Assert.IsType<RAll>(q.Where);
        AssertLive(top.Items[0]);
        var rest = Assert.IsType<RAll>(top.Items[1]);
        Assert.Collection(rest.Items,
            i =>
            {
                var c = Assert.IsType<RCompare>(i);
                Assert.Equal(("parent_id", Op.Eq, (object?)5L), (c.Field.Column, c.Op, c.Value));
            },
            i =>
            {
                var c = Assert.IsType<RCompare>(i);
                Assert.Equal(("id", Op.Ne, (object?)5L), (c.Field.Column, c.Op, c.Value));
            });
    }

    [Fact]
    public void Referenced_by_needs_a_reference_field_of_the_entity()
    {
        Assert.Throws<ArgumentException>(() => QueryResolver.ReferencedBy(Product, Product.Field("sku")!, 1));
        Assert.Throws<ArgumentException>(() => QueryResolver.ReferencedBy(Product, Category.Field("parent")!, 1));
    }
}
