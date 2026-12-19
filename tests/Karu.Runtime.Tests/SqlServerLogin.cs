using System.Data.Common;
using System.Security.Cryptography;
using Karu.Data.SqlServer;

namespace Karu.Runtime.Tests;

/// <summary>A fact that needs a SQL Server; reported as skipped when <c>KARU_TEST_SQLSERVER</c> is unset or empty.</summary>
public sealed class SqlServerFactAttribute : FactAttribute
{
    public SqlServerFactAttribute()
    {
        Skip = SqlServerLogin.CurrentSkipReason;
    }
}

/// <summary>A theory that needs a SQL Server; reported as skipped when <c>KARU_TEST_SQLSERVER</c> is unset or empty.</summary>
public sealed class SqlServerTheoryAttribute : TheoryAttribute
{
    public SqlServerTheoryAttribute()
    {
        Skip = SqlServerLogin.CurrentSkipReason;
    }
}

/// <summary>
/// One SQL Server login, database user and schema <c>t_&lt;guid&gt;</c> in the database of <c>KARU_TEST_SQLSERVER</c> (the admin
/// login, <c>sa</c> in development), for one runtime test (add-sqlserver-provider D16). The test runtime must have been
/// disposed first (its provider's <c>ClearPool</c> frees the login's pooled connections); <see cref="Dispose"/> kills any
/// session left over, removes what the user owns, then the user and the login. Never print the connection strings.
/// </summary>
public sealed class SqlServerLogin : IDisposable
{
    public const string Variable = "KARU_TEST_SQLSERVER";
    public const string SkipReason = Variable + " is not set; SQL Server tests skipped";

    public const string RequiredVariable = "KARU_TEST_SQLSERVER_REQUIRED";

    /// <summary>The skip reason of a SQL Server test: null when a connection is named, or when <paramref name="required"/> is exactly
    /// <c>true</c> (the test then fails in its login, which names the variable); otherwise <see cref="SkipReason"/>.</summary>
    public static string? SkipReasonFor(string? connection, string? required) =>
        connection is { Length: > 0 } || string.Equals(required, "true", StringComparison.Ordinal) ? null : SkipReason;

    /// <summary>The skip reason for the current process environment.</summary>
    public static string? CurrentSkipReason => SkipReasonFor(ServerConnectionString, Environment.GetEnvironmentVariable(RequiredVariable));

    public static string? ServerConnectionString =>
        Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } cs ? cs : null;

    private bool _disposed;

    public SqlServerLogin()
    {
        var server = ServerConnectionString ?? throw new InvalidOperationException(SkipReason);
        Name = "t_" + Guid.NewGuid().ToString("N");
        var secret = RandomNumberGenerator.GetString("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789", 32) + "Aa1!";
        EnsureSnapshotIsolation();
        Admin($"CREATE LOGIN [{Name}] WITH PASSWORD = '{secret}', CHECK_POLICY = OFF");
        Admin($"CREATE USER [{Name}] FOR LOGIN [{Name}] WITH DEFAULT_SCHEMA = [{Name}]");
        Admin($"CREATE SCHEMA [{Name}] AUTHORIZATION [{Name}]");
        Admin($"GRANT CREATE TABLE, CREATE VIEW, CREATE SCHEMA TO [{Name}]");
        ConnectionString = WithLogin(Name, secret);
    }

    /// <summary>A login for sql queries (design D12 of add-sqlserver-migrations): its user is in the role <c>db_datareader</c> and
    /// nothing else, unless a test asks for more. Dropped with the owner, before the owner's objects.</summary>
    public sealed class Reader(string name, string connectionString)
    {
        public string Name { get; } = name;

        /// <summary>The server connection string with this login; never print it.</summary>
        public string ConnectionString { get; } = connectionString;
    }

    private readonly List<Reader> _readers = [];

    /// <summary>
    /// Creates <c>r_&lt;32 hex&gt;</c>: <c>CREATE LOGIN ... CHECK_POLICY = OFF</c>, <c>CREATE USER ... WITH DEFAULT_SCHEMA</c> (this
    /// login's schema unless <paramref name="defaultSchema"/> says otherwise) and <c>ALTER ROLE db_datareader ADD MEMBER</c>.
    /// <paramref name="grantInsertOn"/> (a table of this schema, which must exist) adds <c>GRANT INSERT ON</c> it.
    /// </summary>
    public Reader CreateReader(string? grantInsertOn = null, string? defaultSchema = null)
    {
        var name = "r_" + Guid.NewGuid().ToString("N");
        var secret = RandomNumberGenerator.GetString("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789", 32) + "Aa1!";
        var reader = new Reader(name, WithLogin(name, secret));
        _readers.Add(reader); // registered first, so a failure half way still drops what was created
        Admin($"CREATE LOGIN [{name}] WITH PASSWORD = '{secret}', CHECK_POLICY = OFF");
        Admin($"CREATE USER [{name}] FOR LOGIN [{name}] WITH DEFAULT_SCHEMA = [{defaultSchema ?? Name}]");
        Admin($"ALTER ROLE db_datareader ADD MEMBER [{name}]");
        if (grantInsertOn is not null) Admin($"GRANT INSERT ON [{Name}].[{grantInsertOn}] TO [{name}]");
        return reader;
    }

    private static string WithLogin(string user, string password)
    {
        var builder = new DbConnectionStringBuilder { ConnectionString = ServerConnectionString ?? throw new InvalidOperationException(SkipReason) };
        builder.Remove("Integrated Security");
        builder["User ID"] = user;
        builder["Password"] = password;
        return builder.ConnectionString;
    }

    /// <summary>A connection string of the test server for a login that does not exist, holding <paramref name="password"/>; never print it.</summary>
    public static string WithUnknownLogin(string password) => WithLogin("n_" + Guid.NewGuid().ToString("N"), password);

    /// <summary>The login, user and schema name.</summary>
    public string Name { get; }

    /// <summary>The server connection string with this login; never print it.</summary>
    public string ConnectionString { get; }

    private static void EnsureSnapshotIsolation()
    {
        const string state = "SELECT snapshot_isolation_state FROM sys.databases WHERE name = DB_NAME()";
        if (Scalar(state) == 1) return;
        try { Admin("ALTER DATABASE CURRENT SET ALLOW_SNAPSHOT_ISOLATION ON"); }
        catch (DbException) when (Scalar(state) is 1 or 2) { /* another process is already switching it */ }
        for (var i = 0; i < 150 && Scalar(state) != 1; i++) Thread.Sleep(200);
    }

    private static int Scalar(string sql)
    {
        using var provider = new SqlServerProvider(ServerConnectionString);
        using var connection = provider.Connections.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    private static void Admin(string sql, string? name = null)
    {
        using var provider = new SqlServerProvider(ServerConnectionString);
        using var connection = provider.Connections.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        if (name is not null)
        {
            var p = cmd.CreateParameter();
            p.ParameterName = "@n";
            p.Value = name;
            cmd.Parameters.Add(p);
        }
        cmd.ExecuteNonQuery();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        // The readers go first: their sessions are killed, then their users and logins dropped.
        foreach (var reader in _readers)
        {
            Admin(
                "DECLARE @s nvarchar(max) = N''; " +
                "SELECT @s += N'BEGIN TRY KILL ' + CAST(session_id AS nvarchar(10)) + N'; END TRY BEGIN CATCH IF ERROR_NUMBER() <> 6106 THROW; END CATCH;' FROM sys.dm_exec_sessions WHERE login_name = @n AND session_id <> @@SPID; " +
                "IF @s <> N'' EXEC(@s);", reader.Name);
            Admin($"IF USER_ID(N'{reader.Name}') IS NOT NULL DROP USER [{reader.Name}]; IF SUSER_ID(N'{reader.Name}') IS NOT NULL DROP LOGIN [{reader.Name}];");
        }
        Admin(
            "DECLARE @s nvarchar(max) = N''; " +
            "SELECT @s += N'BEGIN TRY KILL ' + CAST(session_id AS nvarchar(10)) + N'; END TRY BEGIN CATCH IF ERROR_NUMBER() <> 6106 THROW; END CATCH;' FROM sys.dm_exec_sessions WHERE login_name = @n AND session_id <> @@SPID; " +
            "IF @s <> N'' EXEC(@s);", Name);
        // Every object the user owns, whatever the runtime created in its schema, in dependency order.
        Admin(
            "DECLARE @o TABLE (schema_id int); INSERT @o SELECT schema_id FROM sys.schemas WHERE principal_id = USER_ID(@n); " +
            "DECLARE @s nvarchar(max) = N''; " +
            "SELECT @s += N'ALTER TABLE ' + QUOTENAME(SCHEMA_NAME(t.schema_id)) + N'.' + QUOTENAME(t.name) + N' DROP CONSTRAINT ' + QUOTENAME(f.name) + N';' FROM sys.foreign_keys f JOIN sys.tables t ON t.object_id = f.parent_object_id WHERE t.schema_id IN (SELECT schema_id FROM @o); " +
            "SELECT @s += N'DROP VIEW ' + QUOTENAME(SCHEMA_NAME(schema_id)) + N'.' + QUOTENAME(name) + N';' FROM sys.views WHERE schema_id IN (SELECT schema_id FROM @o); " +
            "SELECT @s += N'DROP TABLE ' + QUOTENAME(SCHEMA_NAME(schema_id)) + N'.' + QUOTENAME(name) + N';' FROM sys.tables WHERE schema_id IN (SELECT schema_id FROM @o); " +
            "SELECT @s += N'DROP SCHEMA ' + QUOTENAME(name) + N';' FROM sys.schemas WHERE schema_id IN (SELECT schema_id FROM @o); " +
            "EXEC(@s);", Name);
        Admin($"DROP USER [{Name}]; DROP LOGIN [{Name}];");
    }
}
