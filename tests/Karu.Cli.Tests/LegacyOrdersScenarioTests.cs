using Karu.Cli;

namespace Karu.Cli.Tests;

/// <summary>add-storage-mapping "Mapped tables in the scenario database": the legacy-orders sample runs its scenarios on private
/// databases built from its mapping, with no migrations folder.</summary>
[Collection(CliCollection.Name)]
public sealed class LegacyOrdersScenarioTests
{
    static string Sample()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "samples", "legacy-orders");
    }

    static (int Exit, string Out, string Err) Run(params string[] args)
    {
        var stdout = new StringWriter(); var stderr = new StringWriter();
        return (Program.Run(args, stdout, stderr), stdout.ToString(), stderr.ToString());
    }

    [Fact]
    public void Every_legacy_orders_case_passes_on_a_private_database_without_migrations()
    {
        var sample = Sample();
        Assert.False(Directory.Exists(Path.Combine(sample, "migrations")));
        var first = Run("test", sample);
        Assert.True(first.Exit == 0, first.Out + first.Err);
        Assert.Equal("", first.Err);
        foreach (var name in new[] { "A flagged product is not listed", "A cancelled order is not found", "Deleting an order item removes it", "Creating an order with a customer" })
            Assert.Contains("PASS features/sales/sales.scenarios.yaml", first.Out.Split('\n').Single(l => l.Contains(name)));
        Assert.Contains("4 scenario(s), 4 passed, 0 failed", first.Out);
        Assert.Equal(first, Run("test", sample));
        Assert.False(Directory.Exists(Path.Combine(sample, "migrations")));
        Assert.False(Directory.Exists(Path.Combine(sample, "data")) && Directory.GetFiles(Path.Combine(sample, "data"), "scenario*").Length > 0);
    }

    static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }

    /// <summary>scenario-tests "Storage file for SQL Server" (add-sqlserver-existing-databases 7.3, design D11): a copy with the SQL Server
    /// form of the storage file and a <c>sqlserver</c> data source runs every case on a private SQLite database. The variables that
    /// could name a SQL Server are unset, so a connection attempt would fail the run.</summary>
    [Fact]
    public void Every_legacy_orders_case_passes_with_the_sql_server_storage_form_and_no_sql_server_connection()
    {
        const string variable = "KARU_SQLSERVER_CONNECTION";
        var tmp = Path.Combine(Path.GetTempPath(), "karu-cli-legacy-ss-" + Guid.NewGuid().ToString("N"));
        var saved = new[] { "KARU_TEST_SQLSERVER", variable, "KARU_DATASOURCE" }.ToDictionary(n => n, Environment.GetEnvironmentVariable);
        try
        {
            foreach (var name in saved.Keys) Environment.SetEnvironmentVariable(name, null);
            var copy = Path.Combine(tmp, "legacy-orders");
            CopyDir(Sample(), copy);
            SqlServerCliSample.ApplyForm(copy);
            SqlServerCliSample.AddSqlServer(copy, "sql", variable);   // next to the SQLite default: scenarios need a declared SQLite data source
            var storage = File.ReadAllText(Path.Combine(copy, "infra", "storage", "sales.yaml"));
            Assert.Contains("dialect: sqlserver", storage);
            Assert.Contains("sql: { dialect: sqlserver", File.ReadAllText(Path.Combine(copy, "infra", "datasources.yaml")));
            Assert.Null(Environment.GetEnvironmentVariable("KARU_TEST_SQLSERVER"));
            Assert.Null(Environment.GetEnvironmentVariable(variable));

            var r = Run("test", copy);
            Assert.True(r.Exit == 0, r.Out + r.Err);
            Assert.Equal("", r.Err);
            Assert.Contains("4 scenario(s), 4 passed, 0 failed", r.Out);
            Assert.DoesNotContain("FAIL", r.Out);
            Assert.False(Directory.Exists(Path.Combine(copy, "migrations")));
            Assert.False(Directory.Exists(Path.Combine(copy, "data")) && Directory.GetFiles(Path.Combine(copy, "data"), "scenario*").Length > 0);
        }
        finally
        {
            foreach (var (name, value) in saved) Environment.SetEnvironmentVariable(name, value);
            try { Directory.Delete(tmp, true); } catch (IOException) { }
        }
    }
}
