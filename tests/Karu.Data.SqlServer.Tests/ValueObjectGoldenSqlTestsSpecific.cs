// The shared ValueObjectGoldenSqlTests asserts SQLite/PostgreSQL SQL text (double-quoted names, LIMIT, RETURNING) and has no seam for it, so it is
// left out of this project (see the Compile Remove list in the csproj); this class runs every one of its tests with the SQL Server form.
using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Metamodel;
using Karu.Tests;
using static Karu.Tests.TestSupport;

namespace Karu.Data.SqlServer.Tests;

/// <summary>add-children-and-value-objects group 7: a part-path list query ("Customers by city": billing.city and
/// shipping.city of the same value object, a part after a reference, a user filter and a view on parts) pinned as golden
/// SQL, with every value a parameter. Each provider project runs it.</summary>
public class ValueObjectGoldenSqlTestsSpecific
{
    private static FieldDef P(string name, bool required) =>
        new(name, FieldType.String, Naming.Column(name), Label.ForField("customers", "Address", name), required: required);

    private static readonly ValueObjectDef Address = new("customers", "Address", [P("line1", true), P("city", true), P("country", true)]);

    private static readonly EntityDef Customer = new("customers", "Customer",
    [
        new FieldDef("name", FieldType.String, "name", Label.ForField("customers", "Customer", "name"), required: true),
        FieldDef.ForValue("billing", Label.ForField("customers", "Customer", "billing"), Address, required: true),
        FieldDef.ForValue("shipping", Label.ForField("customers", "Customer", "shipping"), Address),
    ]);

    private static readonly EntityDef Order = new("customers", "Order",
    [
        new FieldDef("reference", FieldType.String, "reference", Label.ForField("customers", "Order", "reference"), required: true),
        new FieldDef("customer", FieldType.Ref, Naming.ReferenceColumn("customer"), Label.ForField("customers", "Order", "customer"),
            required: true, target: new ReferenceTarget("Customers.Customer", Naming.Table("customers", "Customer"))),
    ]);

    private static readonly QueryDef ByCity = new("CustomersByCity", "customers", "Customers.Customer",
        ["name", "billing.city", "shipping.city"], new CondCompare("billing.country", CondOp.Eq, "DE"),
        [new OrderDef("billing.city"), new OrderDef("shipping.city", true)]);

    private static readonly QueryDef OrdersByCity = new("OrdersByCity", "customers", "Customers.Order",
        ["reference", "customer.billing.city"], null, [new OrderDef("customer.billing.city")]);

    private static readonly AppModel Model = new("t", "T",
        [new FeatureDef("customers", "Customers", [Customer, Order], [ByCity, OrdersByCity])],
        new DataSourceDef("default", Karu.Tests.Dialect.Name, null));

    private const string Injection = "'; DROP TABLE x; --";

    private static (string Data, string Count, List<object?> Parameters, string Golden) Compile(QueryDef query, ListRequest request)
    {
        var provider = Karu.Tests.Dialect.OfflineProvider();
        using var _ = provider as IDisposable;
        var resolution = QueryResolver.NamedQuery(Model, query, request, provider.Values);
        Assert.True(resolution.IsValid, string.Join("; ", resolution.Errors));
        var compiled = provider.QueryCompiler.Compile(resolution.Query!);
        return (compiled.Data.Sql, compiled.Count.Sql, compiled.Data.Parameters.Values.ToList(),
            $"-- data\n{compiled.Data}\n\n-- count\n{compiled.Count}\n");
    }

    private static ListRequest Request() => new()
    {
        Filters = ["billing.city:startsWith:Ber", "shipping.city:contains:" + Injection],
        AllowedFilters = ["billing.city", "shipping.city", "billing.country"],
        View = new CondAll([new CondCompare("billing.country", CondOp.In, new object[] { "DE", "AT" }),
            new CondCompare("shipping.city", CondOp.IsNull, false)]),
    };

    [Fact]
    public void Part_path_query_matches_golden() =>
        AssertGolden(Karu.Tests.Dialect.GoldenFile("customer_part_query"), Compile(ByCity, Request()).Golden);

    [Fact]
    public void Part_after_a_reference_matches_golden() =>
        AssertGolden(Karu.Tests.Dialect.GoldenFile("order_part_through_reference_query"), Compile(OrdersByCity, new ListRequest { Sort = "customer.billing.city", Dir = "desc" }).Golden);

    [Fact]
    public void Part_columns_are_quoted_and_repeated_part_names_stay_apart()
    {
        var q = Compile(ByCity, Request());
        Assert.Contains("[billing_city]", q.Data);
        Assert.Contains("[shipping_city]", q.Data);
        Assert.DoesNotContain("[city]", q.Data);
        foreach (var literal in new[] { "DROP", "'; ", "Ber", "ber", "drop", "'DE'", "'AT'" })
        {
            Assert.DoesNotContain(literal, q.Data, StringComparison.Ordinal);
            Assert.DoesNotContain(literal, q.Count, StringComparison.Ordinal);
        }
    }
}
