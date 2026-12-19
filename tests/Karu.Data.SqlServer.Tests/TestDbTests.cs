using System.Data.Common;
using Dapper;
using Karu.Metamodel;
using static Karu.Data.SqlServer.Tests.TestSupport;

namespace Karu.Data.SqlServer.Tests;

/// <summary>Smoke test of the fixture itself (design D16): one login, user and schema per test, and nothing left behind.</summary>
public class TestDbTests
{
    private static int Principals(string name)
    {
        var count = 0;
        TestDb.Admin(c => count =
            c.ExecuteScalar<int>("SELECT COUNT(*) FROM sys.server_principals WHERE name = @name", new { name }) +
            c.ExecuteScalar<int>("SELECT COUNT(*) FROM sys.database_principals WHERE name = @name", new { name }) +
            c.ExecuteScalar<int>("SELECT COUNT(*) FROM sys.schemas WHERE name = @name", new { name }));
        return count;
    }

    [DbFact]
    public void The_default_schema_is_the_test_schema_and_it_starts_empty()
    {
        using var db = new TestDb();
        using var c = db.Open();
        Assert.StartsWith("t_", db.Name);
        Assert.Equal(34, db.Name.Length);
        Assert.Equal(db.Name, Scalar(c, "SELECT SCHEMA_NAME()"));
        Assert.Equal(db.Name, Scalar(c, "SELECT SUSER_SNAME()"));
        Assert.Equal(db.Name, Scalar(c, "SELECT USER_NAME()"));
        Assert.Equal(0, Scalar(c, "SELECT COUNT(*) FROM sys.tables WHERE schema_id = SCHEMA_ID()"));
        Exec(c, "CREATE TABLE t (id bigint)");
        Assert.Equal(1, Scalar(c, "SELECT COUNT(*) FROM sys.tables WHERE schema_id = SCHEMA_ID()"));
        Assert.Equal(db.Name, Scalar(c, "SELECT SCHEMA_NAME(schema_id) FROM sys.tables WHERE name = 't'"));
    }

    private static int Logins(string? name)
    {
        var count = -1;
        TestDb.Admin(c => count = c.ExecuteScalar<int>("SELECT COUNT(*) FROM sys.server_principals WHERE name = @name", new { name }));
        return count;
    }

    [DbFact]
    public void No_reader_login_is_created_unless_a_read_only_session_is_opened()
    {
        using var db = new TestDb();
        using (var c = db.Open()) Exec(c, "CREATE TABLE t (id bigint)");
        Assert.Null(db.ReaderName);
        TestDb.Admin(c => Assert.Equal(0, c.ExecuteScalar<int>("SELECT COUNT(*) FROM sys.database_principals WHERE name LIKE 'r[_]%' AND default_schema_name = @n", new { n = db.Name })));

        using (var session = db.Provider.OpenReadOnlySession())
            Assert.Equal(db.ReaderName, session.Connection.ExecuteScalar<string>("SELECT SUSER_SNAME()", transaction: session.Transaction));
        Assert.StartsWith("r_", db.ReaderName);
        Assert.Equal(1, Logins(db.ReaderName));
        TestDb.Admin(c => Assert.Equal(db.Name, c.ExecuteScalar<string>("SELECT default_schema_name FROM sys.database_principals WHERE name = @n", new { n = db.ReaderName })));
        TestDb.Admin(c => Assert.Equal(1, c.ExecuteScalar<int>(
            "SELECT COUNT(*) FROM sys.database_role_members m JOIN sys.database_principals r ON r.principal_id = m.role_principal_id JOIN sys.database_principals u ON u.principal_id = m.member_principal_id WHERE r.name = N'db_datareader' AND u.name = @n", new { n = db.ReaderName })));
    }

    [DbFact]
    public void The_reader_is_dropped_afterwards()
    {
        string? reader;
        using (var db = new TestDb())
        {
            using (var session = db.Provider.OpenReadOnlySession()) Assert.Equal(1, session.Connection.ExecuteScalar<int>("SELECT 1", transaction: session.Transaction));
            reader = db.ReaderName;
            Assert.Equal(1, Logins(reader));
        }
        Assert.NotNull(reader);
        Assert.Equal(0, Logins(reader));
        TestDb.Admin(c => Assert.Equal(0, c.ExecuteScalar<int>("SELECT COUNT(*) FROM sys.database_principals WHERE name = @n", new { n = reader })));
    }

    [DbFact]
    public void Snapshot_isolation_is_on_in_the_test_database()
    {
        using var db = new TestDb();
        using var c = db.Open();
        Assert.Equal("ON", Scalar(c, "SELECT snapshot_isolation_state_desc FROM sys.databases WHERE name = DB_NAME()"));
    }

    [DbFact]
    public void Two_test_databases_are_separate()
    {
        using var a = new TestDb();
        using var b = new TestDb();
        Assert.NotEqual(a.Name, b.Name);
        using var ca = a.Open();
        using var cb = b.Open();
        Exec(ca, "CREATE TABLE only_in_a (id bigint)");
        Exec(cb, "CREATE TABLE only_in_b (id bigint)");
        Assert.Equal(1, Scalar(ca, "SELECT COUNT(*) FROM sys.tables WHERE name = 'only_in_a'"));
        Assert.Equal(0, Scalar(ca, "SELECT COUNT(*) FROM sys.tables WHERE name = 'only_in_b'"));
        Assert.Equal(0, Scalar(cb, "SELECT COUNT(*) FROM sys.tables WHERE name = 'only_in_a'"));
        Assert.ThrowsAny<DbException>(() => Exec(ca, $"SELECT * FROM [{b.Name}].only_in_b"));
        Assert.ThrowsAny<DbException>(() => Exec(ca, $"CREATE TABLE [{b.Name}].intruder (id bigint)"));
    }

    [DbFact]
    public void After_Dispose_no_login_user_or_schema_remains()
    {
        string name;
        var extra = "x_" + Guid.NewGuid().ToString("N"); // schema names are global to the database
        DbConnection c;
        using (var db = new TestDb())
        {
            name = db.Name;
            c = db.Open();
            Assert.Equal(3, Principals(name));
            Exec(c, "CREATE TABLE parent (id bigint PRIMARY KEY)");
            Exec(c, "CREATE TABLE child (id bigint PRIMARY KEY, parent_id bigint NOT NULL CONSTRAINT fk_child_parent REFERENCES parent (id))");
            Exec(c, "CREATE VIEW parent_view AS SELECT id FROM parent");
            Exec(c, $"CREATE SCHEMA {extra}");
            Exec(c, $"CREATE TABLE {extra}.other (id bigint)");
            Assert.Equal(1, Scalar(c, $"SELECT COUNT(*) FROM sys.tables WHERE schema_id = SCHEMA_ID('{extra}')"));
            // c is still open when the fixture goes: Dispose must still be able to drop the login.
        }
        c.Dispose();

        Assert.Equal(0, Principals(name));
        var objects = -1;
        TestDb.Admin(c => objects = c.ExecuteScalar<int>(
            "SELECT COUNT(*) FROM sys.objects WHERE type IN ('U', 'V', 'F', 'PK', 'P', 'FN') AND OBJECT_SCHEMA_NAME(object_id) IN (@name, @extra)", new { name, extra }));
        Assert.Equal(0, objects);
    }

    [DbFact]
    public void A_text_column_has_the_byte_order_collation_whatever_the_server_default_is()
    {
        using var db = new TestDb();
        using var c = db.Open();
        Exec(c, DdlTests.Render(db.Provider, DdlTests.Brand()));
        Assert.Equal("Latin1_General_100_BIN2", Scalar(c, "SELECT collation_name FROM sys.columns WHERE object_id = OBJECT_ID('catalogue_brand') AND name = 'name'"));
        Exec(c, "CREATE TABLE plain (name nvarchar(20))");
        // A column Karu did not create follows the database's collation, which is why Karu names its own.
        Assert.Equal(Scalar(c, "SELECT CONVERT(nvarchar(128), DATABASEPROPERTYEX(DB_NAME(), 'Collation'))"),
            Scalar(c, "SELECT collation_name FROM sys.columns WHERE object_id = OBJECT_ID('plain') AND name = 'name'"));
    }

    [Fact]
    public void Without_the_variable_every_server_test_is_skipped()
    {
        var unset = Environment.GetEnvironmentVariable(TestDb.Variable) is not { Length: > 0 };
        Assert.Equal(unset, TestDb.ServerConnectionString is null);
        var required = Environment.GetEnvironmentVariable(SqlServerTestLogin.RequiredVariable) == "true";
        var expected = unset && !required ? TestDb.SkipReason : null;
        Assert.Equal(expected, new SqlServerFactAttribute().Skip);
        Assert.Equal(expected, new SqlServerTheoryAttribute().Skip);
        if (unset) Assert.Throws<InvalidOperationException>(() => new SqlServerTestLogin());
    }

    [Fact]
    public void The_skip_reason_names_the_variable()
    {
        Assert.Equal("KARU_TEST_SQLSERVER is not set; SQL Server tests skipped", TestDb.SkipReason);
    }
}
