using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Karu.Runtime.Tests;

/// <summary>
/// Runtime over a temp copy of fixtures/catalogue-views in Development whose <c>postgres</c> data source reads a per-test
/// connection variable, migrated into a fresh schema with the fixture's PostgreSQL scripts and started with
/// <c>--datasource postgres</c>. Disposing it stops the host and drops the schema.
/// </summary>
public sealed class PgViewsRuntimeFactory : WebApplicationFactory<Program>
{
    private readonly PgSchema _schema;

    public string ModelFolder { get; }

    public PgViewsRuntimeFactory()
    {
        var variable = TestSupport.NewConnectionVariable();
        ModelFolder = TestSupport.CopyFixture("catalogue-views", m =>
        {
            var file = Path.Combine(m, "infra", "datasources.yaml");
            var text = File.ReadAllText(file);
            Assert.Contains("KARU_POSTGRES_CONNECTION", text);
            File.WriteAllText(file, text.Replace("KARU_POSTGRES_CONNECTION", variable));
        });
        _schema = new PgSchema();
        try
        {
            TestSupport.MigratePostgres(ModelFolder, _schema.ConnectionString);
            using (TestSupport.SetEnv(
                ("KARU_MODEL", ModelFolder), ("KARU_DATABASE", null), ("KARU_WEB_ROOT", null), ("KARU_DATASOURCE", null),
                ("KARU_MODEL_COMMIT", RuntimeFactory.Commit), (variable, _schema.ConnectionString)))
            {
                _ = Server; // build now, while the environment is set
            }
        }
        catch
        {
            _schema.Dispose();
            throw;
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development"); // the fixture's dev identity
        builder.UseSetting("datasource", "postgres");
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        _schema.Dispose();
        try { Directory.Delete(Path.GetDirectoryName(ModelFolder)!, true); } catch (IOException) { }
    }
}

/// <summary>
/// Task 6.3: the <c>view</c> parameter gives the same statuses and bodies on SQLite and PostgreSQL (spec data-api "View
/// results on every provider"), over HTTP on fixtures/catalogue-views.
/// </summary>
public sealed class PostgresViewApiTests
{
    [PostgresFact]
    public async Task Postgresql_views_match_sqlite()
    {
        var sqlite = await ViewApiCases.Run(false);
        var postgres = await ViewApiCases.Run(true);

        Assert.Equal(sqlite.Count, postgres.Count);
        for (var i = 0; i < sqlite.Count; i++) Assert.Equal(sqlite[i], postgres[i]);

        // The scenario exercised what it claims (same expectations as ViewApiTests).
        ViewApiCases.AssertSpotChecks(postgres);
    }
}
