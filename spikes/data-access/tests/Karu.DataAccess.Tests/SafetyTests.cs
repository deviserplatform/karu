using Dapper;
using Karu.DataAccess;
using Xunit.Abstractions;

namespace Karu.DataAccess.Tests;

/// <summary>Q3: values are always parameters; unknown identifiers/operators are rejected before SQL exists.</summary>
public class SafetyTests(ITestOutputHelper output)
{
    private static QueryRequest Req(params Compare[] filters) =>
        new(Db.Q("OrderReview"), Db.User(), new Dictionary<string, object?> { ["minTotal"] = "100" }, UserFilters: filters);

    private static string Reject(QueryRequest req) =>
        Assert.Throws<QueryValidationException>(() => Db.Engine().Compile(req)).Message;

    [Fact]
    public void Unknown_field_is_rejected() =>
        Assert.Contains("Unknown field 'bogus'", Reject(new QueryRequest(
            Db.Q("OrderReview") with { Fields = ["number", "bogus"] }, Db.User(),
            new Dictionary<string, object?> { ["minTotal"] = "1" })));

    [Fact]
    public void Unknown_field_in_reference_path_is_rejected() =>
        Assert.Contains("Unknown field 'password' on entity 'Customer'", Reject(new QueryRequest(
            Db.Q("OpenOrders") with { Fields = ["customer.password"] }, Db.User())));

    [Fact]
    public void Path_through_non_reference_is_rejected() =>
        Assert.Contains("is not a reference", Reject(new QueryRequest(
            Db.Q("OpenOrders") with { Fields = ["number.length"] }, Db.User())));

    [Fact]
    public void Unknown_operator_is_rejected() =>
        Assert.Contains("Unknown operator 'like'", Reject(Req(new Compare("number", "like", "%"))));

    [Fact]
    public void Operator_names_are_case_sensitive() =>
        Assert.Contains("Unknown operator 'EQ'", Reject(Req(new Compare("number", "EQ", "x"))));

    [Fact]
    public void User_filter_outside_allow_list_is_rejected_even_if_field_exists() =>
        Assert.Contains("Filtering on 'customer.email' is not allowed", Reject(Req(new Compare("customer.email", "eq", "x"))));

    [Fact]
    public void Identifier_injection_in_field_name_is_rejected() =>
        Assert.Contains("is not allowed", Reject(Req(new Compare("number\" = 1; DROP TABLE orders; --", "eq", "x"))));

    [Fact]
    public void Identifier_injection_in_definition_is_rejected_as_unknown_field() =>
        Assert.Contains("Unknown field", Reject(new QueryRequest(
            Db.Q("OpenOrders") with { Fields = ["number; DROP TABLE orders"] }, Db.User())));

    [Fact]
    public void Sort_on_field_not_exposed_is_rejected() =>
        Assert.Contains("Sorting by 'customer.email' is not allowed", Reject(Req() with { Sort = [new SortSpec("customer.email")] }));

    [Theory]
    [InlineData("total", "lots")]
    [InlineData("priority", "1 OR 1=1")]
    [InlineData("status", "Shipped")]
    [InlineData("orderedAt", "yesterday")]
    [InlineData("deliveryDate", "2026-10-05 OR 1=1")]
    public void Values_of_the_wrong_type_are_rejected(string field, string value) =>
        Assert.Contains("is not a valid", Reject(Req(new Compare(field, "eq", value))));

    [Fact]
    public void Contains_on_non_string_is_rejected() =>
        Assert.Contains("only applies to string", Reject(Req(new Compare("total", "contains", "1"))));

    [Fact]
    public void Undeclared_or_missing_parameter_is_rejected()
    {
        Assert.Contains("Missing value for parameter 'minTotal'",
            Reject(new QueryRequest(Db.Q("OrderReview"), Db.User())));
        var def = Db.Q("OpenOrders") with { Where = new Compare("total", "ge", new ParamRef("nope")) };
        Assert.Contains("Undeclared parameter 'nope'", Reject(new QueryRequest(def, Db.User())));
    }

    [Fact]
    public void Page_size_is_capped() =>
        Assert.Contains("Page size", Reject(Req() with { PageSize = 100_000 }));

    [Fact]
    public void Injection_attempt_in_filter_value_is_bound_as_data()
    {
        using var conn = Db.Open();
        const string evil = "x'; DROP TABLE orders; --";
        var r = Db.Engine().Execute(conn, Req(new Compare("number", "eq", evil), new Compare("customer.name", "contains", "' OR 1=1 --")));
        Db.Dump(output, "Injection attempt (values bound as parameters)", r.Compiled!);

        Assert.Empty(r.Rows);
        Assert.DoesNotContain("DROP", r.Compiled!.Data.Sql);
        Assert.Contains(evil, r.Compiled.Data.Parameters.Values);
        Assert.Equal(8, conn.ExecuteScalar<long>("SELECT COUNT(*) FROM orders"));   // table still there
    }

    [Fact]
    public void Customer_name_with_quote_matches_via_parameter()
    {
        using var conn = Db.Open();
        var r = Db.Engine().Execute(conn, Req(new Compare("customer.name", "eq", "O'Brien & Sons")));
        Assert.Equal([5L, 8L], Db.Ids(r));
    }

    [Fact]
    public void No_literal_value_ever_appears_in_compiled_sql()
    {
        var c = Db.Engine().Compile(Req(
            new Compare("status", "in", new List<object?> { "Submitted", "Approved" }),
            new Compare("total", "gt", "12345.67"),
            new Compare("orderedAt", "ge", "2026-10-01T00:00:00Z"),
            new Compare("note", "contains", "rush"),
            new Compare("number", "startsWith", "SO")) with { Page = 3, PageSize = 7 });
        var sql = c.Data.Sql;
        foreach (var literal in new[] { "Submitted", "Approved", "12345", "2026-10-01", "rush", "'SO", "TEST", " 7", " 14" })
            Assert.DoesNotContain(literal, sql);
        // Every value the resolver produced is in the parameter bag.
        Assert.Contains("%rush%", c.Data.Parameters.Values);
        Assert.Contains(12345.67, c.Data.Parameters.Values);
        Assert.Contains("2026-10-01 00:00:00.000", c.Data.Parameters.Values);
    }
}
