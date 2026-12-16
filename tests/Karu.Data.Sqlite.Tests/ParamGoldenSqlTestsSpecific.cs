using Karu.Data.Query;
using Karu.Data.SqlKata;
using Karu.Metamodel;
using static Karu.Data.Sqlite.Tests.TestSupport;
using static Karu.Tests.ParamGoldenSqlTests;

namespace Karu.Data.Sqlite.Tests;

/// <summary>The parts of <c>ParamGoldenSqlTests</c> that name a compiler dialect: the omitted-parameter check on the
/// SQLite, PostgreSQL and SQL Server compilers, and the SQL Server golden of the supplied-parameter query.</summary>
public class ParamGoldenSqlTestsSpecific
{
    private static string Compile(KataDialect dialect, QueryDef query, ListRequest request, out List<object?> parameters)
    {
        var resolution = QueryResolver.NamedQuery(Catalogue(), query, request, new SqliteValueConverter());
        Assert.True(resolution.IsValid, string.Join("; ", resolution.Errors));
        var compiled = new SqlKataQueryCompiler(dialect).Compile(resolution.Query!);
        parameters = compiled.Data.Parameters.Values.ToList();
        return $"-- data\n{compiled.Data}\n\n-- count\n{compiled.Count}\n";
    }

    [Theory]
    [InlineData(KataDialect.Sqlite, "sqlite")]
    [InlineData(KataDialect.PostgreSql, "postgresql")]
    [InlineData(KataDialect.SqlServer, "sqlserver")]
    public void Omitted_parameter_compiles_to_the_sql_of_the_query_without_where(KataDialect dialect, string suffix)
    {
        var request = new ListRequest(Page: "2", Size: "10");
        var omitted = Compile(dialect, Capped, request, out var parameters);
        Assert.Equal(Compile(dialect, Uncapped, request, out _), omitted);
        Assert.Equal(Compile(dialect, Capped, new ListRequest(Page: "2", Size: "10")
            { Params = new Dictionary<string, IReadOnlyList<string>> { ["maxPrice"] = [""] } }, out _), omitted); // empty is absent
        Assert.DoesNotContain("price\" <=", omitted, StringComparison.Ordinal);
        Assert.DoesNotContain("[price] <=", omitted, StringComparison.Ordinal);
        if (dialect != KataDialect.PostgreSql) Karu.Tests.TestSupport.AssertGolden($"product_param_omitted_query.{suffix}.sql", omitted);
    }

    [Theory]
    [InlineData(KataDialect.SqlServer, "sqlserver")]
    public void Supplied_parameter_query_matches_golden(KataDialect dialect, string suffix) =>
        Karu.Tests.TestSupport.AssertGolden($"product_param_query.{suffix}.sql", Compile(dialect, Capped, WithMaxPrice("250.50"), out _));
}
