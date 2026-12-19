using System.Data.Common;
using System.Security.Cryptography;
using Karu.Data.SqlServer;

namespace Karu.Cli.Tests;

/// <summary>A fact that needs a SQL Server; reported as skipped when <c>KARU_TEST_SQLSERVER</c> is unset or empty, unless <c>KARU_TEST_SQLSERVER_REQUIRED</c> is <c>true</c>.</summary>
public sealed class SqlServerCliFactAttribute : FactAttribute
{
    public SqlServerCliFactAttribute()
    {
        Skip = SqlServerCliLogin.CurrentSkipReason;
    }
}

/// <summary>
/// One SQL Server login, database user and schema <c>t_&lt;guid&gt;</c> in the database of <c>KARU_TEST_SQLSERVER</c> (the admin
/// login), for one CLI test. <see cref="Dispose"/> kills the sessions left over, removes what the user owns (triggers go with
/// their tables), then the user and the login. Never print <see cref="ConnectionString"/>.
/// </summary>
public sealed class SqlServerCliLogin : IDisposable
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

    public SqlServerCliLogin()
    {
        _ = ServerConnectionString ?? throw new InvalidOperationException(SkipReason);
        Name = "t_" + Guid.NewGuid().ToString("N");
        var secret = RandomNumberGenerator.GetString("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789", 32) + "Aa1!";
        EnsureSnapshotIsolation();
        Admin($"CREATE LOGIN [{Name}] WITH PASSWORD = '{secret}', CHECK_POLICY = OFF");
        Admin($"CREATE USER [{Name}] FOR LOGIN [{Name}] WITH DEFAULT_SCHEMA = [{Name}]");
        Admin($"CREATE SCHEMA [{Name}] AUTHORIZATION [{Name}]");
        Admin($"GRANT CREATE TABLE, CREATE VIEW, CREATE SCHEMA TO [{Name}]");
        var builder = new DbConnectionStringBuilder { ConnectionString = ServerConnectionString };
        builder.Remove("Integrated Security");
        builder["User ID"] = Name;
        builder["Password"] = secret;
        ConnectionString = builder.ConnectionString;
    }

    /// <summary>The login, user and schema name.</summary>
    public string Name { get; }

    /// <summary>The server connection string with this login; never print it.</summary>
    public string ConnectionString { get; }

    /// <summary>Runs a script (batches separated by <c>GO</c> lines) as this login, so its tables land in this schema.</summary>
    public void Load(string script)
    {
        using var provider = new SqlServerProvider(ConnectionString);
        using var connection = provider.Connections.Open();
        foreach (var batch in new SqlServerMigrationSessionSql().Batches(script))
        {
            if (string.IsNullOrWhiteSpace(batch)) continue;
            using var cmd = connection.CreateCommand();
            cmd.CommandText = batch;
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Runs a scalar query as this login.</summary>
    public object? Scalar(string sql)
    {
        using var provider = new SqlServerProvider(ConnectionString);
        using var connection = provider.Connections.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    private static void EnsureSnapshotIsolation()
    {
        const string state = "SELECT snapshot_isolation_state FROM sys.databases WHERE name = DB_NAME()";
        if (AdminScalar(state) == 1) return;
        try { Admin("ALTER DATABASE CURRENT SET ALLOW_SNAPSHOT_ISOLATION ON"); }
        catch (DbException) when (AdminScalar(state) is 1 or 2) { /* another process is already switching it */ }
        for (var i = 0; i < 150 && AdminScalar(state) != 1; i++) Thread.Sleep(200);
    }

    private static int AdminScalar(string sql)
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

/// <summary>The SQL Server form of the legacy-orders storage file (design D2, copied from the contract of
/// <c>SqlServerSampleStorage</c> in the SQL Server provider tests, which this project cannot reference) and the copies of the
/// sample that the CLI tests edit.</summary>
internal static class SqlServerCliSample
{
    public const string DialectFrom = "dialect: postgresql";
    public const string DialectTo = "dialect: sqlserver";
    public const string TimestampFrom = "type: timestamp";
    public const string TimestampTo = "type: datetime2";
    public const string StoragePath = "infra/storage/sales.yaml";

    /// <summary>The storage file text with exactly the two replacements of D2; fails unless they hit 1 and 3 times.</summary>
    public static string Form(string text)
    {
        Count(text, DialectFrom, 1);
        Count(text, TimestampFrom, 3);
        return text.Replace(DialectFrom, DialectTo, StringComparison.Ordinal).Replace(TimestampFrom, TimestampTo, StringComparison.Ordinal);
    }

    private static void Count(string text, string literal, int expected)
    {
        var n = 0;
        for (var at = text.IndexOf(literal, StringComparison.Ordinal); at >= 0; at = text.IndexOf(literal, at + literal.Length, StringComparison.Ordinal)) n++;
        if (n != expected) throw new InvalidOperationException($"The sample's storage file holds '{literal}' {n} times, not {expected}; the SQL Server form needs updating.");
    }

    /// <summary>Applies the SQL Server form to the storage file of a copy of the sample.</summary>
    public static void ApplyForm(string copy)
    {
        var path = Path.Combine(copy, "infra", "storage", "sales.yaml");
        File.WriteAllText(path, Form(File.ReadAllText(path)));
    }

    /// <summary>Adds a SQL Server data source <paramref name="name"/> next to the sample's others.</summary>
    public static void AddSqlServer(string copy, string name, string variable)
    {
        var path = Path.Combine(copy, "infra", "datasources.yaml");
        var text = File.ReadAllText(path);
        File.WriteAllText(path, text.TrimEnd('\n') + $"\n{name}: {{ dialect: sqlserver, connectionEnv: {variable}, platformSchema: karu_platform }}\n");
    }
}
