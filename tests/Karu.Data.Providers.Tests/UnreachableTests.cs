using Karu.Data.Migrations;
using Karu.Data.PostgreSql;
using static Karu.Data.Providers.Tests.TestSupport;

namespace Karu.Data.Providers.Tests;

/// <summary>Design D7: a PostgreSQL server that cannot be reached is reported as such, without the connection string.</summary>
public class UnreachableTests
{
    private const string NoServer = "Host=127.0.0.1;Port=1;Timeout=2;Username=karu;Password=s3cret;Database=karu";

    [Fact]
    public void Check_reports_one_unreachable_problem_naming_the_data_source()
    {
        using var ws = new Workspace();
        ws.AddScript("postgresql", "0001_create_brand.sql");
        File.WriteAllText(ws.SnapshotPath, Brand().ToJson());
        using var provider = new PostgreSqlProvider(NoServer);

        var problems = MigrationStatus.Check(provider, null, ws.DialectDir("postgresql"), ws.SnapshotPath, Brand(), "postgres");

        var p = Assert.Single(problems);
        Assert.Equal(MigrationProblemKind.Unreachable, p.Kind);
        Assert.StartsWith("Data source 'postgres' cannot be reached: ", p.Message);
        Assert.DoesNotContain("Password=", p.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("s3cret", p.Message);
        Assert.DoesNotContain("0001_create_brand.sql", p.Message);
    }

    [Fact]
    public void Migrate_fails_cleanly_when_unreachable()
    {
        using var ws = new Workspace();
        ws.AddScript("postgresql", "0001_create_brand.sql");
        using var provider = new PostgreSqlProvider(NoServer);

        var r = new MigrationRunner(provider).Migrate(ws.DialectDir("postgresql"), null, "postgres");

        Assert.False(r.Succeeded);
        Assert.Empty(r.Applied);
        Assert.Equal(MigrationFailureKind.Unreachable, r.Failure!.Kind);
        Assert.Equal("", r.Failure.Script);
        Assert.StartsWith("Data source 'postgres' cannot be reached: ", r.Failure.Message);
        Assert.DoesNotContain("s3cret", r.Failure.Message);
    }

    [Fact]
    public void Probe_without_connection_string_is_reported_unreachable_not_thrown()
    {
        using var ws = new Workspace();
        var p = Assert.Single(MigrationStatus.Check(DataSources.Probe("postgresql"), null, ws.DialectDir("postgresql"), ws.SnapshotPath, ModelSnapshot.Empty, "postgres"));
        Assert.Equal("Data source 'postgres' cannot be reached: no connection string", p.Message);
    }
}
