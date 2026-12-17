using System.Data.Common;
using Dapper;
using Karu.Data.Migrations;
using Karu.Data.Platform;
using static Karu.Data.SqlServer.Tests.TestSupport;

namespace Karu.Data.SqlServer.Tests;

/// <summary>sqlserver-dialect "SQL Server database checked before use" (design D12).</summary>
public sealed class DatabaseCheckTests
{
    [Fact]
    public void The_version_message_names_the_data_source_and_the_version_found()
    {
        Assert.Equal("Data source 'sql' runs SQL Server 14; Karu needs SQL Server 2019 or later.", SqlServerDatabaseChecks.VersionMessage("sql", 14));
        Assert.Equal("Data source 'default' runs SQL Server 11; Karu needs SQL Server 2019 or later.", SqlServerDatabaseChecks.VersionMessage("default", 11));
        Assert.Equal(15, SqlServerDatabaseChecks.MinimumMajorVersion);
    }

    [Fact]
    public void The_snapshot_message_prints_the_statement_with_the_database_bracket_quoted()
    {
        Assert.Equal(
            "Data source 'sql': the database does not allow SNAPSHOT isolation, which Karu's reads need. A db_owner can allow it with:\n" +
            "ALTER DATABASE [karu] SET ALLOW_SNAPSHOT_ISOLATION ON;",
            SqlServerDatabaseChecks.SnapshotMessage("sql", "karu"));
        Assert.EndsWith("ALTER DATABASE [a]]b] SET ALLOW_SNAPSHOT_ISOLATION ON;", SqlServerDatabaseChecks.SnapshotMessage("sql", "a]b"));
    }

    [DbFact]
    public void A_database_with_snapshot_isolation_and_no_platform_schema_passes_every_check()
    {
        using var db = new TestDb();
        using var c = db.Open();
        Assert.Empty(SqlServerDatabaseChecks.Check(c, PlatformNames.Default, "sql"));
        Assert.Empty(db.Provider.CheckPlatformSchema(c, "sql"));
        Assert.Empty(db.NewProvider("karu_x").CheckPlatformSchema(c, "sql"));
    }

    private sealed class OwnDatabase : IDisposable
    {
        public string Name { get; } = "t_" + Guid.NewGuid().ToString("N");
        public SqlServerProvider Provider { get; }

        public OwnDatabase()
        {
            TestDb.Admin(c => c.Execute($"CREATE DATABASE [{Name}]"));
            try
            {
                // A new database copies model, where snapshot isolation is normally off; make it so.
                TestDb.Admin(c => c.Execute($"ALTER DATABASE [{Name}] SET ALLOW_SNAPSHOT_ISOLATION OFF"));
                var builder = new DbConnectionStringBuilder { ConnectionString = TestDb.ServerConnectionString! };
                foreach (var key in new[] { "Initial Catalog", "Database" }) builder.Remove(key);
                builder["Database"] = Name;
                Provider = new SqlServerProvider(builder.ConnectionString);
            }
            catch
            {
                Drop();
                throw;
            }
        }

        public int Tables()
        {
            using var c = Provider.Connections.Open();
            return c.QuerySingle<int>("SELECT COUNT(*) FROM sys.tables");
        }

        public void Dispose()
        {
            Provider?.Dispose();
            Drop();
        }

        private void Drop() => TestDb.Admin(c => c.Execute(
            $"IF DB_ID(N'{Name}') IS NOT NULL BEGIN ALTER DATABASE [{Name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{Name}]; END"));
    }

    private static string Script(string dir)
    {
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "0001_create_item.sql"), "CREATE TABLE \"item\" (\"id\" int NOT NULL);\n");
        return dir;
    }

    [DbFact]
    public void Snapshot_isolation_off_refuses_the_migrate_with_the_statement_and_creates_no_table()
    {
        using var own = new OwnDatabase();
        var dir = Script(Path.Combine(Path.GetTempPath(), "karu-sscheck-" + Guid.NewGuid().ToString("N")));
        try
        {
            using (var c = own.Provider.Connections.Open())
                Assert.Equal("OFF", c.QuerySingle<string>("SELECT snapshot_isolation_state_desc FROM sys.databases WHERE name = DB_NAME()"));

            var result = new MigrationRunner(own.Provider).Migrate(dir, dataSourceName: "sql");

            var failure = Assert.IsType<MigrationFailure>(result.Failure);
            Assert.Equal(MigrationFailureKind.PlatformSchema, failure.Kind);
            Assert.Equal(
                "Data source 'sql': the database does not allow SNAPSHOT isolation, which Karu's reads need. A db_owner can allow it with:\n" +
                $"ALTER DATABASE [{own.Name}] SET ALLOW_SNAPSHOT_ISOLATION ON;", failure.Message);
            Assert.Empty(result.Applied);
            Assert.Equal(0, own.Tables());
            // The status check reports the same refusal and still creates nothing.
            var problems = MigrationStatus.Check(own.Provider, null, dir, Path.Combine(dir, "model-snapshot.json"), ModelSnapshot.Empty, "sql");
            Assert.Contains(problems, p => p.Kind == MigrationProblemKind.PlatformSchema && p.Message.Contains($"ALTER DATABASE [{own.Name}] SET ALLOW_SNAPSHOT_ISOLATION ON;"));
            Assert.Equal(0, own.Tables());

            // Snapshot isolation on: the printed statement makes both the migrate and the platform start succeed.
            TestDb.Admin(c => c.Execute(failure.Message.Split('\n')[1]));
            var again = new MigrationRunner(own.Provider).Migrate(dir, dataSourceName: "sql");
            Assert.True(again.Succeeded, again.Failure?.Message);
            Assert.Equal(["0001_create_item.sql"], again.Applied);
            new PlatformMigrationRunner(own.Provider.PlatformMigrations).Initialize();
            using var check = own.Provider.Connections.Open();
            Assert.Empty(own.Provider.CheckPlatformSchema(check, "sql"));
            Assert.Equal(17 + 1 + 1, own.Tables()); // 16 platform tables, both journals, item
        }
        finally { Directory.Delete(dir, true); }
    }
}
