using Karu.Data.Query;
using Karu.Metamodel;

namespace Karu.Data.Tests;

/// <summary>add-sql-queries design D1.1: <see cref="ParamPruning.Prune"/>.</summary>
public class ParamPruningTests
{
    private static readonly IReadOnlySet<string> None = new HashSet<string>();
    private static IReadOnlySet<string> Some(params string[] names) => new HashSet<string>(names);

    private static CondCompare Lit(string path, object value) => new(path, CondOp.Eq, value);
    private static CondCompare Par(string path, string name, CondOp op = CondOp.Le) => new(path, op, new ParamRef(name));

    [Fact]
    public void Null_stays_null() => Assert.Null(ParamPruning.Prune(null, None));

    [Fact]
    public void A_literal_comparison_is_never_pruned()
    {
        var c = Lit("status", "Active");
        Assert.Same(c, ParamPruning.Prune(c, None));
    }

    [Fact]
    public void A_whole_where_is_removed_when_its_only_parameter_is_omitted()
    {
        Assert.Null(ParamPruning.Prune(Par("price", "maxPrice"), None));
        Assert.Null(ParamPruning.Prune(Par("price", "maxPrice"), Some("other")));
        var supplied = Par("price", "maxPrice");
        Assert.Same(supplied, ParamPruning.Prune(supplied, Some("maxPrice")));
    }

    [Fact]
    public void Inside_all_the_comparison_is_dropped_and_the_rest_stays()
    {
        var status = Lit("status", "Active");
        var pruned = Assert.IsType<CondAll>(ParamPruning.Prune(new CondAll([status, Par("price", "maxPrice")]), None));
        Assert.Same(status, Assert.Single(pruned.Items));
    }

    [Fact]
    public void Inside_any_only_the_other_branches_remain()
    {
        var status = Lit("status", "Active");
        var pruned = Assert.IsType<CondAny>(ParamPruning.Prune(new CondAny([status, Par("price", "maxPrice")]), None));
        Assert.Same(status, Assert.Single(pruned.Items));
    }

    [Fact]
    public void Inside_not_the_not_is_removed_with_its_comparison()
    {
        Assert.Null(ParamPruning.Prune(new CondNot(Par("price", "maxPrice", CondOp.Gt)), None));
        var kept = new CondNot(Par("price", "maxPrice", CondOp.Gt));
        Assert.Same(kept, ParamPruning.Prune(kept, Some("maxPrice")));
    }

    [Fact]
    public void A_nested_all_left_empty_is_removed_in_turn()
    {
        var status = Lit("status", "Active");
        var where = new CondAny([status, new CondAll([Par("price", "a"), new CondNot(Par("price", "b"))])]);
        var pruned = Assert.IsType<CondAny>(ParamPruning.Prune(where, None));
        Assert.Same(status, Assert.Single(pruned.Items));
        // Everything omitted: the where is gone.
        Assert.Null(ParamPruning.Prune(new CondAll([new CondAny([Par("price", "a")]), new CondNot(Par("price", "b"))]), None));
    }

    [Fact]
    public void Only_the_omitted_names_are_pruned()
    {
        var where = new CondAll([Par("price", "maxPrice"), Par("price", "minPrice", CondOp.Ge), Lit("status", "Active")]);
        var pruned = Assert.IsType<CondAll>(ParamPruning.Prune(where, Some("minPrice")));
        Assert.Equal(["price", "status"], pruned.Items.Select(i => ((CondCompare)i).Path));
        Assert.Equal(CondOp.Ge, ((CondCompare)pruned.Items[0]).Op);
        Assert.Same(where, ParamPruning.Prune(where, Some("maxPrice", "minPrice")));
    }

    [Fact]
    public void A_required_parameter_is_never_pruned_because_callers_supply_it()
    {
        // The resolver adds every required parameter to the supplied set (a missing one is an error before pruning).
        var where = new CondAll([Par("brand", "brand", CondOp.Eq), Par("price", "maxPrice")]);
        var pruned = Assert.IsType<CondAll>(ParamPruning.Prune(where, Some("brand")));
        var kept = Assert.IsType<CondCompare>(Assert.Single(pruned.Items));
        Assert.Equal(("brand", new ParamRef("brand")), (kept.Path, kept.Value));
    }

    [Fact]
    public void In_with_a_list_of_literals_is_untouched()
    {
        var c = new CondCompare("status", CondOp.In, new object[] { "Draft" });
        Assert.Same(c, ParamPruning.Prune(new CondAll([c]), None) is CondAll a ? a.Items[0] : null);
    }
}
