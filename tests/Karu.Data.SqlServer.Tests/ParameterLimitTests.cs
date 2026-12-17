using System.Data.Common;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Data.SqlKata;
using Karu.Metamodel;
using static Karu.Data.SqlServer.Tests.TestSupport;

namespace Karu.Data.SqlServer.Tests;

/// <summary>sqlserver-dialect "SQL Server parameter limit" (design D9): the limit is 2,100 bound values in one statement; the
/// compiler refuses more before anything is sent.</summary>
public class ParameterLimitTests
{
    private static ResolvedQuery InQuery(int values, string output = "c0")
    {
        var name = new ResolvedField("name", "t0", "name", Field("name", FieldType.String), output);
        // One real value, the rest cannot match; the statement still binds all of them.
        var list = Enumerable.Range(0, values - 1).Select(i => (object)$"none-{i}").Append("Acme").ToList();
        return new ResolvedQuery("catalogue_brand", "t0", [name], [], new RCompare(name, Op.In, list), [], null, null);
    }

    private static void Run(DbConnection c, CompiledSql sql, Action<IEnumerable<dynamic>> check)
    {
        var parameters = new DynamicParameters();
        foreach (var (key, value) in sql.Parameters) parameters.Add(key, value);
        check(c.Query(sql.Sql, parameters).ToList());
    }

    private static void CreateBrand(TestDb db)
    {
        using var c = db.Open();
        Exec(c, DdlTests.Render(db.Provider, DdlTests.Brand()));
        Exec(c, "INSERT INTO catalogue_brand (name) VALUES (N'Acme'), (N'Other')");
    }

    [Fact]
    public void The_provider_passes_its_limit_to_the_compiler()
    {
        using var provider = new SqlServerProvider(null);
        Assert.Equal(2098, provider.Limits.MaxParameters);
        Assert.Equal(2098, provider.QueryCompiler.Compile(InQuery(2098)).Data.Parameters.Count);
        var ex = Assert.Throws<TooManyValuesException>(() => provider.QueryCompiler.Compile(InQuery(2099)));
        Assert.Equal(2099, ex.Needed);
        Assert.Equal(2098, ex.Limit);
        Assert.Equal("This request needs 2099 values in one database statement, but SQL Server accepts at most 2098; send fewer records or values at once.", ex.Message);
    }

    [Fact]
    public void Over_the_limit_nothing_can_have_been_sent_because_the_provider_has_no_connection()
    {
        // No connection string: Connections.Open() would throw InvalidOperationException, so the TooManyValuesException can only come
        // from compiling, before any connection exists.
        using var provider = new SqlServerProvider(null);
        Assert.Throws<InvalidOperationException>(() => provider.Connections.Open());
        Assert.Throws<TooManyValuesException>(() => provider.QueryCompiler.Compile(InQuery(5000)));
    }

    [DbFact]
    public void A_list_query_binding_exactly_the_limit_runs_on_the_server()
    {
        using var db = new TestDb();
        CreateBrand(db);
        var compiled = db.Provider.QueryCompiler.Compile(InQuery(db.Provider.Limits.MaxParameters));
        Assert.Equal(2098, compiled.Data.Parameters.Count);
        Assert.Equal(2098, compiled.Count.Parameters.Count);
        using var c = db.Open();
        Run(c, compiled.Data, rows => Assert.Equal("Acme", Assert.Single(rows).c0));
        Assert.Equal(1, c.ExecuteScalar<int>(compiled.Count.Sql, ToParameters(compiled.Count)));
    }

    private static DynamicParameters ToParameters(CompiledSql sql)
    {
        var parameters = new DynamicParameters();
        foreach (var (key, value) in sql.Parameters) parameters.Add(key, value);
        return parameters;
    }

    [DbFact]
    public void The_limit_is_the_most_the_server_runs_2100_parameters_minus_the_two_of_sp_executesql()
    {
        using var db = new TestDb();
        CreateBrand(db);
        // A compiler without a limit shows what the server does with more bound values than the provider's limit.
        var unlimited = new SqlKataQueryCompiler(KataDialect.SqlServer);
        using var c = db.Open();
        foreach (var n in new[] { db.Provider.Limits.MaxParameters - 1, db.Provider.Limits.MaxParameters })
            Assert.Single(c.Query(unlimited.Compile(InQuery(n)).Data.Sql, ToParameters(unlimited.Compile(InQuery(n)).Data)).ToList());
        var over = unlimited.Compile(InQuery(db.Provider.Limits.MaxParameters + 1));
        var error = Assert.ThrowsAny<DbException>(() => c.Query(over.Data.Sql, ToParameters(over.Data)).ToList());
        Assert.Equal("The incoming request has too many parameters. The server supports a maximum of 2100 parameters. Reduce the number of parameters and resend the request.", error.Message);
        // 2,100 bound values do not run either: that is why the limit is 2,098 (design D9).
        var protocol = unlimited.Compile(InQuery(2100));
        Assert.ThrowsAny<DbException>(() => c.Query(protocol.Data.Sql, ToParameters(protocol.Data)).ToList());
    }

    private static int CachedStatements(string marker)
    {
        var found = 0;
        TestDb.Admin(c => found = c.ExecuteScalar<int>(
            "SELECT COUNT(*) FROM sys.dm_exec_query_stats qs CROSS APPLY sys.dm_exec_sql_text(qs.sql_handle) t WHERE t.text LIKE @like",
            new { like = "%" + marker + "%" }));
        return found;
    }

    [DbFact]
    public void One_more_than_the_limit_sends_no_statement_to_the_server()
    {
        using var db = new TestDb();
        CreateBrand(db);
        // The select alias is the marker: it is part of the statement text, so the server's statement cache shows whether the
        // statement ran.
        var sent = "g5sent" + Guid.NewGuid().ToString("N");
        var refused = "g5refused" + Guid.NewGuid().ToString("N");
        using var c = db.Open();

        var atLimit = db.Provider.QueryCompiler.Compile(InQuery(db.Provider.Limits.MaxParameters, sent));
        Run(c, atLimit.Data, rows => Assert.Single(rows));
        Assert.True(CachedStatements(sent) >= 1, "the control statement should be in the server's cache");

        Assert.Throws<TooManyValuesException>(() => db.Provider.QueryCompiler.Compile(InQuery(db.Provider.Limits.MaxParameters + 1, refused)));
        Assert.Equal(0, CachedStatements(refused));
    }

    [DbFact]
    public void A_refused_statement_that_the_server_would_have_run_leaves_no_trace_in_its_cache()
    {
        using var db = new TestDb();
        CreateBrand(db);
        var limited = new SqlKataQueryCompiler(KataDialect.SqlServer, maxParameters: 5);
        var unlimited = new SqlKataQueryCompiler(KataDialect.SqlServer);
        var refused = "g5refused" + Guid.NewGuid().ToString("N");
        var control = "g5control" + Guid.NewGuid().ToString("N");
        using var c = db.Open();

        // Six values are fine for the server; only the limit refuses them.
        Assert.Throws<TooManyValuesException>(() => limited.Compile(InQuery(6, refused)));
        Assert.Equal(0, CachedStatements(refused));

        // The same query shape, compiled without the limit and sent, does show up.
        Run(c, unlimited.Compile(InQuery(6, control)).Data, rows => Assert.Single(rows));
        Assert.True(CachedStatements(control) >= 1);
    }
}
