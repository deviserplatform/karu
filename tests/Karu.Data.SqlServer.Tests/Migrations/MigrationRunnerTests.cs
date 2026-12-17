using Dapper;
using Karu.Data.Migrations;
using static Karu.Data.SqlServer.Tests.TestSupport;

namespace Karu.Data.SqlServer.Tests.Migrations;

/// <summary>Script batches on SQL Server (design D14): every batch of a script runs in the script's one transaction.</summary>
public sealed class MigrationRunnerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "karu-ssrun-" + Guid.NewGuid().ToString("N"));

    public MigrationRunnerTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, true);

    private string Write(string name, string text)
    {
        File.WriteAllText(Path.Combine(_dir, name), text, new System.Text.UTF8Encoding(false));
        return text;
    }

    private static int Count(System.Data.Common.DbConnection c, string sql) => Convert.ToInt32(Scalar(c, sql));

    [DbFact]
    public void Add_and_fill_across_a_batch()
    {
        using var db = new TestDb();
        var text = Write("0001_create_item.sql",
            "CREATE TABLE \"item\" (\"id\" int NOT NULL PRIMARY KEY, \"name\" nvarchar(40) NOT NULL);\n" +
            "INSERT INTO \"item\" VALUES (1, N'one');\n" +
            "GO\n" +
            "CREATE VIEW \"item_names\" AS SELECT \"name\" FROM \"item\";\n");
        var result = new MigrationRunner(db.Provider).Migrate(_dir);

        Assert.True(result.Succeeded, result.Failure?.Message);
        Assert.Equal(["0001_create_item.sql"], result.Applied);
        using var c = db.Open();
        Assert.Equal("one", Scalar(c, "SELECT \"name\" FROM \"item_names\""));
        var row = Assert.Single(c.Query<AppliedMigration>(db.Provider.Journal.SelectApplied));
        Assert.Equal("0001_create_item.sql", row.Name);
        Assert.Equal(Checksum.Of(text), row.Checksum);
    }

    [DbFact]
    public void A_second_run_applies_nothing()
    {
        using var db = new TestDb();
        Write("0001_create_item.sql", "CREATE TABLE \"item\" (\"id\" int NOT NULL);\nGO\nCREATE VIEW \"item_ids\" AS SELECT \"id\" FROM \"item\";\n");
        Write("0002_fill_item.sql", "INSERT INTO \"item\" VALUES (1);\n");
        var runner = new MigrationRunner(db.Provider);
        Assert.Equal(["0001_create_item.sql", "0002_fill_item.sql"], runner.Migrate(_dir).Applied);

        var again = runner.Migrate(_dir);
        Assert.True(again.Succeeded, again.Failure?.Message);
        Assert.Empty(again.Applied);
        using var c = db.Open();
        Assert.Equal(1, Count(c, "SELECT COUNT(*) FROM \"item\""));
        Assert.Equal(2, Count(c, "SELECT COUNT(*) FROM \"karu_migrations\""));
    }

    [DbFact]
    public void A_failing_second_batch_leaves_no_table_and_no_journal_row()
    {
        using var db = new TestDb();
        Write("0001_broken.sql", "CREATE TABLE \"item\" (\"id\" int NOT NULL);\nGO\nCREATE VIEW \"item_ids\" AS SELECT \"missing\" FROM \"item\";\n");
        var result = new MigrationRunner(db.Provider).Migrate(_dir);

        Assert.Empty(result.Applied);
        var failure = Assert.IsType<MigrationFailure>(result.Failure);
        Assert.Equal(MigrationFailureKind.ScriptFailed, failure.Kind);
        Assert.Equal("0001_broken.sql", failure.Script);
        Assert.Contains("missing", failure.Message);
        using var c = db.Open();
        Assert.Equal(0, Count(c, "SELECT COUNT(*) FROM sys.tables WHERE name = N'item' AND schema_id = SCHEMA_ID()"));
        Assert.Equal(0, Count(c, "SELECT COUNT(*) FROM \"karu_migrations\""));
        // The failed script is still pending: after the fix the next run applies it.
        Write("0001_broken.sql", "CREATE TABLE \"item\" (\"id\" int NOT NULL);\nGO\nCREATE VIEW \"item_ids\" AS SELECT \"id\" FROM \"item\";\n");
        Assert.Equal(["0001_broken.sql"], new MigrationRunner(db.Provider).Migrate(_dir).Applied);
    }

    [DbFact]
    public void Go_inside_a_string_runs_as_one_batch_and_is_stored()
    {
        using var db = new TestDb();
        Write("0001_create_note.sql", "CREATE TABLE \"note\" (\"id\" int NOT NULL, \"body\" nvarchar(200) NOT NULL);\n");
        Write("0002_fill_note.sql", "INSERT INTO \"note\" VALUES (1, N'first\nGO\nlast');\n");
        var result = new MigrationRunner(db.Provider).Migrate(_dir);

        Assert.True(result.Succeeded, result.Failure?.Message);
        Assert.Equal(2, result.Applied.Count);
        using var c = db.Open();
        Assert.Equal("first\nGO\nlast", Scalar(c, "SELECT \"body\" FROM \"note\" WHERE \"id\" = 1"));
    }

    [DbFact]
    public void Go_with_a_count_fails_the_script_naming_it_and_the_line_and_runs_none_of_it()
    {
        using var db = new TestDb();
        Write("0001_create_item.sql", "CREATE TABLE \"item\" (\"id\" int NOT NULL);\n");
        Write("0002_counted.sql", "INSERT INTO \"item\" VALUES (1);\nGO 2\nINSERT INTO \"item\" VALUES (2);\n");
        var result = new MigrationRunner(db.Provider).Migrate(_dir);

        Assert.Equal(["0001_create_item.sql"], result.Applied);
        var failure = Assert.IsType<MigrationFailure>(result.Failure);
        Assert.Equal(MigrationFailureKind.ScriptFailed, failure.Kind);
        Assert.Equal("0002_counted.sql", failure.Script);
        Assert.Equal("Migration 0002_counted.sql line 2: GO with a count is not supported; repeat the statement or remove the count.", failure.Message);
        using var c = db.Open();
        Assert.Equal(0, Count(c, "SELECT COUNT(*) FROM \"item\""));
    }

    [DbFact]
    public void The_journal_goes_into_the_platform_schema_which_the_runner_creates()
    {
        using var db = new TestDb();
        var schema = "m_" + Guid.NewGuid().ToString("N");
        try
        {
            var provider = db.NewProvider(schema);
            Write("0001_create_item.sql", $"CREATE TABLE \"item\" (\"id\" int NOT NULL);\n");
            var result = new MigrationRunner(provider).Migrate(_dir);
            Assert.True(result.Succeeded, result.Failure?.Message);
            using var c = provider.Connections.Open();
            Assert.Equal(1, Count(c, $"SELECT COUNT(*) FROM \"{schema}\".\"karu_migrations\""));
            Assert.Empty(new MigrationRunner(provider).Migrate(_dir).Applied);
        }
        finally
        {
            TestDb.Admin(a =>
            {
                Exec(a, $"IF OBJECT_ID(N'[{schema}].[karu_migrations]', N'U') IS NOT NULL DROP TABLE [{schema}].[karu_migrations];");
                Exec(a, $"IF SCHEMA_ID(N'{schema}') IS NOT NULL DROP SCHEMA [{schema}];");
            });
        }
    }
}
