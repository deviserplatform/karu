using System.Data.Common;
using Karu.Data.Dialect;
using static Karu.Tests.TestSupport;

namespace Karu.Tests;

public class ReadOnlySessionTests
{
    private static TestDb Seeded()
    {
        var db = new TestDb();
        using var c = db.Open();
        foreach (var statement in Dialect.SqlSessionSeed) Exec(c, statement);
        return db;
    }

    private static void Unchanged(TestDb db)
    {
        using var c = db.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT v FROM t ORDER BY id";
        using var reader = cmd.ExecuteReader();
        var values = new List<string>();
        while (reader.Read()) values.Add(reader.GetString(0));
        Assert.Equal(["a", "b"], values);
    }

    private static void ExecIn(ReadOnlySession s, string sql)
    {
        using var cmd = s.Connection.CreateCommand();
        cmd.Transaction = s.Transaction;
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    [DbFact]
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
}
