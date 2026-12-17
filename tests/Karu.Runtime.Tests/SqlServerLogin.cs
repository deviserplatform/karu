using System.Data.Common;
using System.Security.Cryptography;
using Karu.Data.SqlServer;

namespace Karu.Runtime.Tests;

/// <summary>A fact that needs a SQL Server; reported as skipped when <c>KARU_TEST_SQLSERVER</c> is unset or empty.</summary>
public sealed class SqlServerFactAttribute : FactAttribute
{
    public SqlServerFactAttribute()
    {
        if (SqlServerLogin.ServerConnectionString is null) Skip = SqlServerLogin.SkipReason;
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
        var builder = new DbConnectionStringBuilder { ConnectionString = server };
        builder.Remove("Integrated Security");
        builder["User ID"] = Name;
        builder["Password"] = secret;
        ConnectionString = builder.ConnectionString;
    }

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
