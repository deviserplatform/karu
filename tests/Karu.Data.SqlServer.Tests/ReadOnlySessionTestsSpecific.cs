using System.Data.Common;
using Karu.Data.Dialect;
using Karu.Metamodel;
using static Karu.Data.SqlServer.Tests.TestSupport;

namespace Karu.Data.SqlServer.Tests;

/// <summary>The SQL Server error number of an exception, read by name (the test project has no driver reference of its own).</summary>
internal static class SqlErrorNumber
{
    public static int Of(Exception? error)
    {
        Assert.Equal("SqlException", error?.GetType().Name);
        return (int)error!.GetType().GetProperty("Number")!.GetValue(error)!;
    }
}

/// <summary>The read-only session tests that use this provider's statements or errors; the identical ones are in the shared <c>ReadOnlySessionTests</c>.</summary>
public class ReadOnlySessionTestsSpecific
{
    private static TestDb Seeded()
    {
        var db = new TestDb();
        using var c = db.Open();
        foreach (var statement in Karu.Tests.Dialect.SqlSessionSeed) Exec(c, statement);
        return db;
    }

    private static void Unchanged(TestDb db)
    {
        using var c = db.Open();
        Assert.Equal(2, Scalar(c, "SELECT COUNT(*) FROM t"));
        Assert.Equal("a,b", Scalar(c, "SELECT STRING_AGG(v, ',') WITHIN GROUP (ORDER BY id) FROM t"));
        Assert.Equal(0, Scalar(c, "SELECT COUNT(*) FROM sys.tables WHERE name IN ('u', 'scratch')"));
    }

    private static object? ExecIn(ReadOnlySession s, string sql)
    {
        using var cmd = s.Connection.CreateCommand();
        cmd.Transaction = s.Transaction;
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    [DbTheory]
    [InlineData("INSERT INTO t (v) VALUES (N'x')")]
    [InlineData("UPDATE t SET v = N'x'")]
    [InlineData("DELETE FROM t")]
    [InlineData("CREATE TABLE u (id int)")]
    [InlineData("SELECT v INTO scratch FROM t")]
    [InlineData("DROP TABLE t")]
    [InlineData("TRUNCATE TABLE t")]
    [InlineData("WITH d AS (SELECT TOP (1) * FROM t) DELETE FROM d")]
    [InlineData("ALTER TABLE t ADD extra int")]
    public void Write_statements_are_refused_and_the_data_is_unchanged(string sql)
    {
        using var db = Seeded();
        using (var session = db.Provider.OpenReadOnlySession())
        {
            var number = SqlErrorNumber.Of(Record.Exception(() => ExecIn(session, sql)));
            Assert.True(number is 229 or 262 or 1088 or 3701, $"error {number}"); // permission denied; 1088 and 3701: the object is hidden from the user
        }
        Unchanged(db);
    }

    [DbFact]
    public void A_temporary_table_is_not_a_write_to_the_database()
    {
        using var db = Seeded();
        using (var session = db.Provider.OpenReadOnlySession())
            Assert.Equal(1, ExecIn(session, "CREATE TABLE #scratch (id int); SELECT 1"));
        Unchanged(db);
    }

    [DbFact]
    public void Commit_then_a_write_in_one_batch_is_refused()
    {
        using var db = Seeded();
        using (var session = db.Provider.OpenReadOnlySession())
            Assert.ThrowsAny<DbException>(() => ExecIn(session, "COMMIT; INSERT INTO t (v) VALUES (N'x')"));
        Unchanged(db);
    }

    [DbFact]
    public void Reads_work_in_a_read_committed_transaction_that_is_rolled_back_and_closed_on_dispose()
    {
        using var db = Seeded();
        DbConnection connection;
        DbTransaction transaction;
        using (var session = db.Provider.OpenReadOnlySession())
        {
            connection = session.Connection;
            transaction = session.Transaction;
            Assert.Equal(2, ExecIn(session, "SELECT COUNT(*) FROM t"));
            Assert.Equal(System.Data.IsolationLevel.ReadCommitted, transaction.IsolationLevel);
            Assert.StartsWith("r_", (string)ExecIn(session, "SELECT USER_NAME()")!);
            Assert.Equal(db.ReaderName, ExecIn(session, "SELECT SUSER_SNAME()"));
        }
        Assert.Equal(System.Data.ConnectionState.Closed, connection.State);
        Assert.Null(transaction.Connection); // rolled back and disposed
        // A later session starts clean, and a writer gets in at once.
        using var writer = db.Open();
        Exec(writer, "INSERT INTO t (v) VALUES (N'c')");
        Assert.Equal(3, Scalar(writer, "SELECT COUNT(*) FROM t"));
    }

    [DbFact]
    public void A_failed_statement_leaves_the_session_disposable_and_no_transaction_open()
    {
        using var db = Seeded();
        using (var session = db.Provider.OpenReadOnlySession())
            Assert.ThrowsAny<DbException>(() => ExecIn(session, "INSERT INTO t (v) VALUES (N'x')"));
        using var writer = db.Open();
        Exec(writer, "DELETE FROM t WHERE v = N'b'");
        Assert.Equal(1, Scalar(writer, "SELECT COUNT(*) FROM t"));
    }

    [DbFact]
    public void The_read_only_pool_is_not_the_application_pool()
    {
        using var db = Seeded();
        using var session = db.Provider.OpenReadOnlySession();
        using var app = db.Open();
        Assert.NotEqual(Scalar(app, "SELECT SUSER_SNAME()"), ExecIn(session, "SELECT SUSER_SNAME()"));
    }

    [Fact]
    public void Without_a_read_only_connection_string_the_session_does_not_open()
    {
        using var provider = new SqlServerProvider("Server=localhost");
        Assert.Equal("no read-only connection string", Assert.Throws<InvalidOperationException>(() => provider.OpenReadOnlySession()).Message);
    }

    [Fact]
    public void Parameter_types_follow_the_storage_form()
    {
        var values = new SqlServerValueConverter();
        Assert.Equal(System.Data.DbType.String, values.ParameterType(FieldType.String));
        Assert.Equal(System.Data.DbType.Int64, values.ParameterType(FieldType.Int));
        Assert.Equal(System.Data.DbType.Int64, values.ParameterType(FieldType.Ref));
        Assert.Equal(System.Data.DbType.Int64, values.ParameterType(FieldType.Id));
        Assert.Equal(System.Data.DbType.Decimal, values.ParameterType(FieldType.Decimal));
        Assert.Equal(System.Data.DbType.Boolean, values.ParameterType(FieldType.Bool));
        Assert.Equal(System.Data.DbType.Date, values.ParameterType(FieldType.Date));
        Assert.Equal(System.Data.DbType.DateTimeOffset, values.ParameterType(FieldType.DateTime));
        Assert.Throws<NotSupportedException>(() => values.ParameterType(FieldType.Enum));
        Assert.Throws<NotSupportedException>(() => values.ParameterType(FieldType.Value));
    }
}
