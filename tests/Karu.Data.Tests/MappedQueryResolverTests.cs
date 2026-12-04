using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Metamodel;
using static Karu.Data.Tests.MappedReadModelG5;

namespace Karu.Data.Tests;

/// <summary>add-storage-mapping 5.1: the live condition and the resolver for mapped entities (design D7).</summary>
public class MappedQueryResolverTests
{
    private static readonly AppModel Mapped = MappedReadModelG5.Model();

    private static ResolvedQuery List(EntityDef e, ListRequest? request = null) =>
        QueryResolver.ListQuery(Mapped, e, request ?? new ListRequest()).Query!;

    private static IEnumerable<ResolvedField> Fields(RCondition? c) => c switch
    {
        null => [],
        RCompare x => [x.Field],
        RNotTrue x => [x.Field],
        RNot x => Fields(x.Inner),
        RAll x => x.Items.SelectMany(Fields),
        RAny x => x.Items.SelectMany(Fields),
        _ => throw new NotSupportedException(c.GetType().Name),
    };

    [Fact]
    public void Mapped_entities_never_resolve_deleted_at_or_id_unless_mapped()
    {
        foreach (var e in new[] { Category, Customer, Product, Order, Item, ProductSales })
        {
            var q = List(e);
            var all = q.Select.Concat(Fields(q.Where)).Concat(q.OrderBy.Select(o => o.Field)).Select(f => f.Column).ToList();
            Assert.DoesNotContain("deleted_at", all);
            Assert.Equal(e.Id.Column != "id", !all.Contains("id"));
            Assert.Contains(e.Id.Column, all);
            Assert.Throws<InvalidOperationException>(() => e.DeletedAt);
        }
    }

    [Fact]
    public void A_deleted_at_path_is_not_a_field_of_a_mapped_entity()
    {
        var error = Assert.Single(QueryResolver.ListQuery(Mapped, Product, new ListRequest(Sort: "deletedAt")).Errors);
        Assert.Equal("unknownField", error.Code);
    }

    [Fact]
    public void A_flag_is_live_when_not_true_and_comes_first()
    {
        var q = List(Product);
        var all = Assert.IsType<RAll>(q.Where);
        var live = Assert.IsType<RNotTrue>(Assert.Single(all.Items));
        Assert.Equal(("t0", "is_deleted"), (live.Field.TableAlias, live.Field.Column));
    }

    [Fact]
    public void A_timestamp_is_live_when_null()
    {
        var live = Assert.IsType<RCompare>(Assert.IsType<RAll>(List(Order).Where).Items[0]);
        Assert.Equal(Op.IsNull, live.Op);
        Assert.Equal(true, live.Value);
        Assert.Equal("CancelledAt", live.Field.Column);
    }

    [Fact]
    public void Without_soft_delete_there_is_no_condition()
    {
        Assert.Null(List(Category).Where);
        Assert.Null(List(ProductSales).Where);
        Assert.Null(LiveCondition.For(Customer, "t0"));
        Assert.Null(QueryResolver.Lookup(Mapped, Customer, null, null).Query!.Where);
    }

    [Fact]
    public void The_live_condition_stays_before_the_id_and_the_row_filter()
    {
        var byId = Assert.IsType<RAll>(QueryResolver.ById(Mapped, Product, 7).Where);
        Assert.IsType<RNotTrue>(byId.Items[0]);
        var eq = Assert.IsType<RCompare>(byId.Items[1]);
        Assert.Equal("product_id", eq.Field.Column);
        var byIdNoSoft = Assert.IsType<RAll>(QueryResolver.ById(Mapped, Category, 7).Where);
        Assert.Equal("category_id", Assert.IsType<RCompare>(Assert.Single(byIdNoSoft.Items)).Field.Column);
    }

    [Fact]
    public void Joins_use_the_target_key_column_and_the_tie_break_sorts_on_the_key()
    {
        var q = List(Order, new ListRequest(Sort: "customer"));
        var join = Assert.Single(q.Joins);
        Assert.Equal(("j_customer", "Customers", "t0", "CustomerID", "CustomerID"),
            (join.Alias, join.Table, join.ParentAlias, join.ForeignKeyColumn, join.TargetIdColumn));
        Assert.Equal(["j_customer.CompanyName", "t0.OrderID"], q.OrderBy.Select(o => $"{o.Field.TableAlias}.{o.Field.Column}"));
        // The display column of the reference is the joined company name.
        Assert.Contains(q.Select, f => f.DisplayOf == "customer" && f.Column == "CompanyName");
    }

    [Fact]
    public void A_named_query_joins_through_a_mapped_reference()
    {
        var q = QueryResolver.NamedQuery(Mapped, Mapped.FindQuery("sales", "OrdersByCustomer")!, new ListRequest(), new FakeValues()).Query!;
        Assert.Equal("OrderID", q.Select[0].Column);
        Assert.Equal("CustomerID", Assert.Single(q.Joins).TargetIdColumn);
        Assert.Equal("OrderID", q.OrderBy[^1].Field.Column);
    }

    [Fact]
    public void A_schema_goes_to_the_query_and_to_the_joins()
    {
        Assert.Equal("stock", List(Item).Schema);
        Assert.Null(List(Product).Schema);
        Assert.Equal("stock", Assert.Single(List(Item, new ListRequest(Sort: "slot")).Joins).Schema);
    }

    [Fact]
    public void Lookup_orders_by_display_text_then_the_key()
    {
        var q = QueryResolver.Lookup(Mapped, Customer, "ab", null).Query!;
        Assert.Equal(["CustomerID", "CompanyName"], q.Select.Select(f => f.Column));
        Assert.Equal(["CompanyName", "CustomerID"], q.OrderBy.Select(o => o.Field.Column));
    }

    [Fact]
    public void Existence_and_reference_counts_use_the_mapped_columns()
    {
        var exists = QueryResolver.Exists(Product, 3);
        Assert.Equal("product_id", exists.Select[0].Column);
        Assert.IsType<RNotTrue>(Assert.IsType<RAll>(exists.Where).Items[0]);
        var used = QueryResolver.ReferencedBy(Product, Product.Field("category")!, 3);
        Assert.Equal("category_id", Assert.IsType<RCompare>(Assert.IsType<RAll>(used.Where).Items[1]).Field.Column);
    }

    [Fact]
    public void User_filters_resolve_through_a_mapped_reference()
    {
        var parsed = UserFilters.Parse(Mapped, Order, ["customer.companyName:eq:Acme", "shipCity:eq:Berlin"],
            ["customer.companyName", "shipCity"]);
        Assert.Empty(parsed.Errors);
        Assert.Equal(2, parsed.Conditions.Count);
    }

    private sealed class FakeValues : IValueConverter
    {
        public object? ToDb(FieldDef field, object? value) => value;
        public object? FromDb(FieldDef field, object? stored) => stored;
    }
}
