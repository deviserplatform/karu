using System.Data.Common;
using Karu.Data.Dialect;
using static Karu.Data.Sqlite.Tests.TestSupport;

namespace Karu.Data.Sqlite.Tests;

public class ReadOnlySessionTests
{
    private static TempDb Seeded()
    {
        var db = new TempDb();
        using var c = db.Open();
        Exec(c, "CREATE TABLE t (id INTEGER PRIMARY KEY, v TEXT)");
        Exec(c, "INSERT INTO t (v) VALUES ('a'), ('b')");
        return db;
    }

    private static void Unchanged(TempDb db) => Assert.Equal("a,b", Scalar(OpenForCheck(db), "SELECT group_concat(v) FROM t"));

    private static DbConnection OpenForCheck(TempDb db) => db.Open();

    private static void ExecIn(ReadOnlySession s, string sql)
    {
        using var cmd = s.Connection.CreateCommand();
        cmd.Transaction = s.Transaction;
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    [Theory]
    [InlineData("INSERT INTO t (v) VALUES ('x')")]
    [InlineData("UPDATE t SET v = 'x'")]
    [InlineData("DELETE FROM t")]
    [InlineData("CREATE TABLE u (id INTEGER)")]
    [InlineData("CREATE TEMP TABLE scratch (id INTEGER)")]
    [InlineData("DROP TABLE t")]
    public void Write_statements_are_refused_and_the_data_is_unchanged(string sql)
    {
        using var db = Seeded();
        using (var session = db.Provider.OpenReadOnlySession())
            Assert.ThrowsAny<DbException>(() => ExecIn(session, sql));
        Unchanged(db);
    }

    [Fact]
    public void Turning_query_only_off_does_not_make_the_session_writable()
    {
        using var db = Seeded();
        using (var session = db.Provider.OpenReadOnlySession())
        {
            ExecIn(session, "PRAGMA query_only = OFF");
            Assert.ThrowsAny<DbException>(() => ExecIn(session, "INSERT INTO t (v) VALUES ('x')"));
        }
        Unchanged(db);
    }

    [Fact]
    public void Attaching_another_file_does_not_make_it_writable()
    {
        using var db = Seeded();
        using var other = Seeded();
        using (var session = db.Provider.OpenReadOnlySession())
        {
            try { ExecIn(session, $"ATTACH DATABASE '{other.Path.Replace("'", "''")}' AS o"); }
            catch (DbException) { /* refused outright is as good */ }
            Assert.ThrowsAny<DbException>(() => ExecIn(session, "INSERT INTO o.t (v) VALUES ('x')"));
        }
        Unchanged(db);
        Unchanged(other);
    }

    [Fact]
    public void Commit_inside_a_statement_does_not_open_a_writable_session()
    {
        using var db = Seeded();
        using (var session = db.Provider.OpenReadOnlySession())
        {
            try { ExecIn(session, "COMMIT; INSERT INTO t (v) VALUES ('x')"); }
            catch (DbException) { /* refused is fine */ }
        }
        Unchanged(db);
    }

    [Fact]
    public void Reads_work_and_the_session_is_rolled_back_and_closed_on_dispose()
    {
        using var db = Seeded();
        DbConnection connection;
        using (var session = db.Provider.OpenReadOnlySession())
        {
            connection = session.Connection;
            using var cmd = session.Connection.CreateCommand();
            cmd.Transaction = session.Transaction;
            cmd.CommandText = "SELECT COUNT(*) FROM t";
            Assert.Equal(2L, cmd.ExecuteScalar());
        }
        Assert.Equal(System.Data.ConnectionState.Closed, connection.State);
        // No lock is left behind: a writer gets in at once.
        using var writer = db.Open();
        Exec(writer, "INSERT INTO t (v) VALUES ('c')");
        Assert.Equal(3L, Scalar(writer, "SELECT COUNT(*) FROM t"));
    }

    [Fact]
    public void A_failed_statement_leaves_the_session_disposable_and_the_file_unlocked()
    {
        using var db = Seeded();
        using (var session = db.Provider.OpenReadOnlySession())
            Assert.ThrowsAny<DbException>(() => ExecIn(session, "INSERT INTO t (v) VALUES ('x')"));
        using var writer = db.Open();
        Exec(writer, "DELETE FROM t WHERE v = 'b'");
        Assert.Equal(1L, Scalar(writer, "SELECT COUNT(*) FROM t"));
    }

    [Fact]
    public void The_session_reads_under_the_deferred_transaction_with_foreign_keys_on()
    {
        using var db = Seeded();
        using var session = db.Provider.OpenReadOnlySession();
        using var cmd = session.Connection.CreateCommand();
        cmd.Transaction = session.Transaction;
        cmd.CommandText = "PRAGMA foreign_keys";
        Assert.Equal(1L, cmd.ExecuteScalar());
        cmd.CommandText = "PRAGMA query_only";
        Assert.Equal(1L, cmd.ExecuteScalar());
    }

    [Fact]
    public void Parameter_types_follow_the_storage_form()
    {
        var values = new SqliteValueConverter();
        Assert.Equal(System.Data.DbType.String, values.ParameterType(Karu.Metamodel.FieldType.String));
        Assert.Equal(System.Data.DbType.Int64, values.ParameterType(Karu.Metamodel.FieldType.Int));
        Assert.Equal(System.Data.DbType.Int64, values.ParameterType(Karu.Metamodel.FieldType.Ref));
        Assert.Equal(System.Data.DbType.Int64, values.ParameterType(Karu.Metamodel.FieldType.Id));
        Assert.Equal(System.Data.DbType.Double, values.ParameterType(Karu.Metamodel.FieldType.Decimal));
        Assert.Equal(System.Data.DbType.Int64, values.ParameterType(Karu.Metamodel.FieldType.Bool));
        Assert.Equal(System.Data.DbType.String, values.ParameterType(Karu.Metamodel.FieldType.Date));
        Assert.Equal(System.Data.DbType.String, values.ParameterType(Karu.Metamodel.FieldType.DateTime));
        Assert.Throws<NotSupportedException>(() => values.ParameterType(Karu.Metamodel.FieldType.Enum));
    }
}
