using System.Data.Common;
using Karu.Data.Dialect;
using Karu.Metamodel;
using static Karu.Data.PostgreSql.Tests.TestSupport;

namespace Karu.Data.PostgreSql.Tests;

public class ReadOnlySessionTests
{
    private static PgSchema Seeded()
    {
        var schema = new PgSchema();
        using var c = schema.Open();
        Exec(c, "CREATE TABLE t (id bigserial PRIMARY KEY, v text)");
        Exec(c, "INSERT INTO t (v) VALUES ('a'), ('b')");
        return schema;
    }

    private static void Unchanged(PgSchema schema)
    {
        using var c = schema.Open();
        Assert.Equal("a,b", Scalar(c, "SELECT string_agg(v, ',' ORDER BY id) FROM t"));
    }

    private static object? ExecIn(ReadOnlySession s, string sql)
    {
        using var cmd = s.Connection.CreateCommand();
        cmd.Transaction = s.Transaction;
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    [PostgresTheory]
    [InlineData("INSERT INTO t (v) VALUES ('x')")]
    [InlineData("UPDATE t SET v = 'x'")]
    [InlineData("DELETE FROM t")]
    [InlineData("CREATE TABLE u (id int)")]
    [InlineData("CREATE TEMP TABLE scratch (id int)")]
    [InlineData("DROP TABLE t")]
    [InlineData("TRUNCATE t")]
    [InlineData("WITH d AS (DELETE FROM t RETURNING v) SELECT v FROM d")]
    [InlineData("WITH i AS (INSERT INTO t (v) VALUES ('x') RETURNING v) SELECT v FROM i")]
    [InlineData("SELECT nextval('t_id_seq')")]
    public void Write_statements_are_refused_and_the_data_is_unchanged(string sql)
    {
        using var schema = Seeded();
        using (var session = schema.Provider.OpenReadOnlySession())
        {
            var error = Assert.ThrowsAny<DbException>(() => ExecIn(session, sql));
            Assert.Equal("25006", error.SqlState); // read_only_sql_transaction
        }
        Unchanged(schema);
        using var c = schema.Open();
        Assert.Equal(2L, Scalar(c, "SELECT last_value FROM t_id_seq")); // the refused nextval did not advance the sequence
    }

    [PostgresFact]
    public void Set_transaction_read_write_is_refused_even_before_any_query()
    {
        using var schema = Seeded();
        using (var session = schema.Provider.OpenReadOnlySession())
            Assert.ThrowsAny<DbException>(() => ExecIn(session, "SET TRANSACTION READ WRITE"));
        Unchanged(schema);
    }

    [PostgresFact]
    public void Set_transaction_read_write_after_a_query_does_not_make_the_session_writable()
    {
        using var schema = Seeded();
        using (var session = schema.Provider.OpenReadOnlySession())
        {
            Assert.Equal(2L, ExecIn(session, "SELECT COUNT(*) FROM t"));
            Assert.ThrowsAny<DbException>(() => ExecIn(session, "SET TRANSACTION READ WRITE"));
        }
        Unchanged(schema);
    }

    [PostgresFact]
    public void Turning_transaction_read_only_off_is_refused()
    {
        using var schema = Seeded();
        using (var session = schema.Provider.OpenReadOnlySession())
        {
            Assert.ThrowsAny<DbException>(() => ExecIn(session, "SET transaction_read_only = off"));
        }
        Unchanged(schema);
    }

    [PostgresFact]
    public void Reads_work_and_the_session_is_rolled_back_and_closed_on_dispose()
    {
        using var schema = Seeded();
        DbConnection connection;
        DbTransaction transaction;
        using (var session = schema.Provider.OpenReadOnlySession())
        {
            connection = session.Connection;
            transaction = session.Transaction;
            Assert.Equal(2L, ExecIn(session, "SELECT COUNT(*) FROM t"));
            Assert.Equal("on", ExecIn(session, "SHOW transaction_read_only"));
        }
        Assert.Equal(System.Data.ConnectionState.Closed, connection.State);
        Assert.Throws<ObjectDisposedException>(() => transaction.Connection);
        // A later pooled session starts clean: read-only again, and a writer gets in at once.
        using var writer = schema.Open();
        Exec(writer, "INSERT INTO t (v) VALUES ('c')");
        Assert.Equal(3L, Scalar(writer, "SELECT COUNT(*) FROM t"));
    }

    [PostgresFact]
    public void A_failed_statement_leaves_the_session_disposable_and_no_transaction_open()
    {
        using var schema = Seeded();
        DbTransaction transaction;
        using (var session = schema.Provider.OpenReadOnlySession())
        {
            transaction = session.Transaction;
            Assert.ThrowsAny<DbException>(() => ExecIn(session, "INSERT INTO t (v) VALUES ('x')"));
        }
        Assert.Throws<ObjectDisposedException>(() => transaction.Connection);
        using var writer = schema.Open();
        Exec(writer, "DELETE FROM t WHERE v = 'b'");
        Assert.Equal(1L, Scalar(writer, "SELECT COUNT(*) FROM t"));
    }

    [PostgresFact]
    public void Commit_inside_a_statement_does_not_open_a_writable_session()
    {
        using var schema = Seeded();
        using (var session = schema.Provider.OpenReadOnlySession())
        {
            try { ExecIn(session, "COMMIT; INSERT INTO t (v) VALUES ('x')"); }
            catch (DbException) { /* refused is fine */ }
        }
        Unchanged(schema);
    }

    [PostgresFact]
    public void Parameter_types_follow_the_storage_form()
    {
        var values = new PostgreSqlValueConverter();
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
