using System.Collections.Concurrent;
using System.Data.Common;
using System.Security.Cryptography;
using Dapper;
using Karu.Data.SqlServer;

namespace Karu.Data.SqlServer.Tests;

/// <summary>
/// One SQL Server login, database user and schema <c>t_&lt;guid&gt;</c> for one test (design D16). The admin connection is the
/// one of <c>KARU_TEST_SQLSERVER</c> (<c>sa</c> in development). <see cref="Dispose"/> drops everything the user owns, then the
/// user and the login; a provider of the test must have been disposed first (its <c>ClearPool</c> frees the login's pooled
/// connections), and any session left over is killed so <c>DROP LOGIN</c> cannot fail on it.
/// </summary>
public sealed class SqlServerTestLogin : IDisposable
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

    // Never disposed: the pool of the admin connection serves every test of the process.
    private static readonly Lazy<SqlServerConnectionFactory> AdminFactory = new(() =>
        new SqlServerConnectionFactory(ServerConnectionString ?? throw new InvalidOperationException(SkipReason)));

    // The admin connections of the other databases the shared tests run in (see the database parameter of the constructor).
    private static readonly ConcurrentDictionary<string, SqlServerConnectionFactory> OtherAdminFactories = new();

    private static readonly object SnapshotGate = new();
    private static bool _snapshotChecked;
    private readonly SqlServerConnectionFactory _admin;

    /// <summary>The test server's connection string (the admin login), or null when the variable is unset or empty.</summary>
    public static string? ServerConnectionString =>
        Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } cs ? cs : null;

    private bool _disposed;
    private readonly string _server;
    private readonly List<ReaderLogin> _readers = [];
    private ReaderLogin? _defaultReader;

    /// <param name="databaseSuffix">When set, the login lives in the database named like the test database plus this suffix (created
    /// on first use with <c>READ_COMMITTED_SNAPSHOT</c> and <c>ALLOW_SNAPSHOT_ISOLATION</c> on), not in the test database itself. The
    /// shared tests assume a reader on another connection never waits for an open writer, as on PostgreSQL and SQLite; that is how
    /// SQL Server behaves with row versioning (the default of Azure SQL Database), not with the default READ COMMITTED.</param>
    public SqlServerTestLogin(string? databaseSuffix = null)
    {
        var server = ServerConnectionString ?? throw new InvalidOperationException(SkipReason);
        EnsureSnapshotIsolation();
        if (databaseSuffix is not null)
        {
            server = WithDatabase(server, EnsureVersionedDatabase(databaseSuffix, out var other));
            _admin = other;
        }
        else _admin = AdminFactory.Value;
        _server = server;
        Name = "t_" + Guid.NewGuid().ToString("N");
        Password = RandomPassword();
        AdminOn(_admin, c =>
        {
            c.Execute($"CREATE LOGIN [{Name}] WITH PASSWORD = '{Password}', CHECK_POLICY = OFF");
            c.Execute($"CREATE USER [{Name}] FOR LOGIN [{Name}] WITH DEFAULT_SCHEMA = [{Name}]");
            c.Execute($"CREATE SCHEMA [{Name}] AUTHORIZATION [{Name}]"); // CREATE SCHEMA must start its batch
            c.Execute($"GRANT CREATE TABLE, CREATE VIEW, CREATE SCHEMA TO [{Name}]");
        });
        ConnectionString = SqlServerConnectionFactory.WithLogin(server, Name, Password);
    }

    /// <summary>A second login for sql queries (design D4/D9/D10 of add-sqlserver-migrations): its user is in the role
    /// <c>db_datareader</c> and nothing else, unless a test asks for more. Dropped with the owner; <see cref="Name"/> is
    /// <c>r_</c> plus 32 hex digits.</summary>
    public sealed class ReaderLogin(string name, string connectionString)
    {
        public string Name { get; } = name;

        /// <summary>The server connection string with this login; never print it.</summary>
        public string ConnectionString { get; } = connectionString;
    }

    /// <summary>
    /// Creates a reader login: <c>CREATE LOGIN [r_...] WITH PASSWORD = ..., CHECK_POLICY = OFF</c>, <c>CREATE USER [r_...] FOR LOGIN
    /// [r_...] WITH DEFAULT_SCHEMA = [&lt;schema&gt;]</c> and <c>ALTER ROLE db_datareader ADD MEMBER [r_...]</c>. The default schema
    /// is the owner's (<see cref="Name"/>) unless <paramref name="defaultSchema"/> says otherwise. <paramref name="grantInsertOn"/>
    /// (a table in the owner's schema, which must exist) adds <c>GRANT INSERT ON [&lt;owner&gt;].[&lt;table&gt;]</c>.
    /// </summary>
    public ReaderLogin CreateReader(string? grantInsertOn = null, string? defaultSchema = null)
    {
        var name = "r_" + Guid.NewGuid().ToString("N");
        var password = RandomPassword();
        var schema = defaultSchema ?? Name;
        var reader = new ReaderLogin(name, SqlServerConnectionFactory.WithLogin(_server, name, password));
        // Registered first, so a failure half way still drops what was created.
        _readers.Add(reader);
        AdminOn(_admin, c =>
        {
            c.Execute($"CREATE LOGIN [{name}] WITH PASSWORD = '{password}', CHECK_POLICY = OFF");
            c.Execute($"CREATE USER [{name}] FOR LOGIN [{name}] WITH DEFAULT_SCHEMA = [{schema}]");
            c.Execute($"ALTER ROLE db_datareader ADD MEMBER [{name}]");
            if (grantInsertOn is not null) c.Execute($"GRANT INSERT ON [{Name}].[{grantInsertOn}] TO [{name}]");
        });
        return reader;
    }

    /// <summary>The reader of <see cref="CreateReader"/> without options, created on the first call.</summary>
    public ReaderLogin Reader() => _defaultReader ??= CreateReader();

    /// <summary>The default reader's login name, or null while no read-only session has asked for it.</summary>
    public string? ReaderName => _defaultReader?.Name;

    /// <summary>The login, user and schema name, <c>t_</c> plus 32 hex digits.</summary>
    public string Name { get; }

    /// <summary>The login's password: 32 random letters and digits followed by <c>Aa1!</c>.</summary>
    public string Password { get; }

    /// <summary>The server connection string with the login replaced by this one; never print it.</summary>
    public string ConnectionString { get; }

    /// <summary>Runs <paramref name="action"/> on an open connection of the admin login.</summary>
    public static void Admin(Action<DbConnection> action) => AdminOn(AdminFactory.Value, action);

    /// <summary>Runs <paramref name="action"/> on an open admin connection of the database this login lives in.</summary>
    public void AdminHere(Action<DbConnection> action) => AdminOn(_admin, action);

    private static void AdminOn(SqlServerConnectionFactory factory, Action<DbConnection> action)
    {
        using var connection = factory.Open();
        action(connection);
    }

    private static string WithDatabase(string connectionString, string database)
    {
        var builder = new DbConnectionStringBuilder { ConnectionString = connectionString };
        builder.Remove("Initial Catalog");
        builder["Database"] = database;
        return builder.ConnectionString;
    }

    /// <summary>Creates the database <c>&lt;test database&gt;&lt;suffix&gt;</c> when missing and turns row versioning on; returns its name and an admin factory for it.</summary>
    private static string EnsureVersionedDatabase(string suffix, out SqlServerConnectionFactory factory)
    {
        var name = "";
        Admin(c => name = c.ExecuteScalar<string>("SELECT DB_NAME()")! + suffix);
        lock (SnapshotGate)
        {
            Admin(c =>
            {
                c.Execute($"IF DB_ID(N'{name}') IS NULL CREATE DATABASE [{name}]");
                if (c.ExecuteScalar<int>("SELECT is_read_committed_snapshot_on FROM sys.databases WHERE name = @n", new { n = name }) == 0)
                    c.Execute($"ALTER DATABASE [{name}] SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE");
                if (c.ExecuteScalar<int>("SELECT snapshot_isolation_state FROM sys.databases WHERE name = @n", new { n = name }) != 1)
                {
                    c.Execute($"ALTER DATABASE [{name}] SET ALLOW_SNAPSHOT_ISOLATION ON");
                    for (var i = 0; i < 150 && c.ExecuteScalar<int>("SELECT snapshot_isolation_state FROM sys.databases WHERE name = @n", new { n = name }) != 1; i++)
                        Thread.Sleep(200);
                }
            });
        }
        factory = OtherAdminFactories.GetOrAdd(name, n => new SqlServerConnectionFactory(WithDatabase(ServerConnectionString!, n)));
        return name;
    }

    /// <summary>A new open connection of the admin login; the caller disposes it.</summary>
    public static DbConnection OpenAdmin() => AdminFactory.Value.Open();

    /// <summary>Allows SNAPSHOT isolation in the test database once per process (the read snapshot of group 5 needs it).</summary>
    private static void EnsureSnapshotIsolation()
    {
        lock (SnapshotGate)
        {
            if (_snapshotChecked) return;
            const string state = "SELECT snapshot_isolation_state FROM sys.databases WHERE name = DB_NAME()";
            Admin(c =>
            {
                if (c.ExecuteScalar<int>(state) != 1)
                {
                    try { c.Execute("ALTER DATABASE CURRENT SET ALLOW_SNAPSHOT_ISOLATION ON"); }
                    catch (DbException) when (c.ExecuteScalar<int>(state) is 1 or 2) { /* another process is already switching it */ }
                    for (var i = 0; i < 150 && c.ExecuteScalar<int>(state) != 1; i++) Thread.Sleep(200);
                }
            });
            _snapshotChecked = true;
        }
    }

    private static string RandomPassword()
    {
        const string alphabet = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
        return RandomNumberGenerator.GetString(alphabet, 32) + "Aa1!";
    }

    // Kills what is left of the login's sessions (a provider of the test was disposed first and its pools are clear), then drops it.
    private static void DropLogin(DbConnection c, string name)
    {
        c.Execute(
            "DECLARE @s nvarchar(max) = N''; " +
            "SELECT @s += N'BEGIN TRY KILL ' + CAST(session_id AS nvarchar(10)) + N'; END TRY BEGIN CATCH IF ERROR_NUMBER() <> 6106 THROW; END CATCH;' FROM sys.dm_exec_sessions WHERE login_name = @n AND session_id <> @@SPID; " +
            "IF @s <> N'' EXEC(@s);", new { n = name });
        c.Execute($"IF USER_ID(N'{name}') IS NOT NULL DROP USER [{name}]; IF SUSER_ID(N'{name}') IS NOT NULL DROP LOGIN [{name}];");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        AdminOn(_admin, c =>
        {
            foreach (var reader in _readers) DropLogin(c, reader.Name);
            c.Execute(
                "DECLARE @s nvarchar(max) = N''; " +
                "SELECT @s += N'BEGIN TRY KILL ' + CAST(session_id AS nvarchar(10)) + N'; END TRY BEGIN CATCH IF ERROR_NUMBER() <> 6106 THROW; END CATCH;' FROM sys.dm_exec_sessions WHERE login_name = @n AND session_id <> @@SPID; " +
                "IF @s <> N'' EXEC(@s);", new { n = Name });
            // Every schema the user owns, whatever the test created in it, in dependency order.
            const string owned = "(SELECT schema_id FROM sys.schemas WHERE principal_id = USER_ID(@n))";
            foreach (var drop in new[]
            {
                $"SELECT N'ALTER TABLE ' + QUOTENAME(SCHEMA_NAME(t.schema_id)) + N'.' + QUOTENAME(t.name) + N' DROP CONSTRAINT ' + QUOTENAME(f.name) + N';' FROM sys.foreign_keys f JOIN sys.tables t ON t.object_id = f.parent_object_id WHERE t.schema_id IN {owned}",
                $"SELECT N'DROP VIEW ' + QUOTENAME(SCHEMA_NAME(schema_id)) + N'.' + QUOTENAME(name) + N';' FROM sys.views WHERE schema_id IN {owned}",
                $"SELECT N'DROP ' + CASE WHEN type = 'P' THEN N'PROCEDURE ' ELSE N'FUNCTION ' END + QUOTENAME(SCHEMA_NAME(schema_id)) + N'.' + QUOTENAME(name) + N';' FROM sys.objects WHERE type IN ('P', 'FN', 'IF', 'TF') AND schema_id IN {owned}",
                $"SELECT N'DROP TABLE ' + QUOTENAME(SCHEMA_NAME(schema_id)) + N'.' + QUOTENAME(name) + N';' FROM sys.tables WHERE schema_id IN {owned}",
                $"SELECT N'DROP SEQUENCE ' + QUOTENAME(SCHEMA_NAME(schema_id)) + N'.' + QUOTENAME(name) + N';' FROM sys.sequences WHERE schema_id IN {owned}",
                $"SELECT N'DROP SCHEMA ' + QUOTENAME(name) + N';' FROM sys.schemas WHERE principal_id = USER_ID(@n)",
            })
            {
                foreach (var statement in c.Query<string>(drop, new { n = Name }).ToList()) c.Execute(statement);
            }
            c.Execute($"DROP USER [{Name}]; DROP LOGIN [{Name}];");
        });
    }
}
