using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>
/// Runtime over a temp copy of fixtures/catalogue-refs with a <c>postgres</c> data source, migrated into a fresh schema
/// and started with <c>--datasource postgres</c>. Disposing it stops the host (closing the provider's pool) and drops the schema.
/// </summary>
public sealed class PgRefsRuntimeFactory : WebApplicationFactory<Program>
{
    private readonly PgSchema _schema;

    public string ModelFolder { get; }
    public CapturingLoggerProvider Logs { get; } = new();

    public PgRefsRuntimeFactory()
    {
        var variable = TestSupport.NewConnectionVariable();
        ModelFolder = TestSupport.CopyFixture("catalogue-refs", m => TestSupport.AddPostgresDataSource(m, variable));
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
        // The factory hands host settings to Program as arguments: this arrives as --datasource=postgres.
        builder.UseSetting("datasource", "postgres");
        builder.ConfigureLogging(l => l.AddProvider(Logs));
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
/// Task 7.3: the same requests against SQLite (fixtures/catalogue-refs) and PostgreSQL give the same statuses and bodies:
/// list, create (201), duplicate SKU (422), named queries and lookups.
/// </summary>
public sealed class PostgresApiTests
{
    [PostgresFact]
    public async Task Postgresql_serves_the_same_json_as_sqlite()
    {
        var sqlite = await RefsApiCases.Run(false);
        var postgres = await RefsApiCases.Run(true);

        Assert.Equal(sqlite.Count, postgres.Count);
        for (var i = 0; i < sqlite.Count; i++) Assert.Equal(sqlite[i], postgres[i]);

        RefsApiCases.AssertSpotChecks(postgres);
    }

    [PostgresFact]
    public async Task Startup_log_names_dialect_postgresql()
    {
        using var f = new PgRefsRuntimeFactory();
        using var c = f.CreateClient();
        Assert.Equal(HttpStatusCode.OK, (await c.GetAsync("/api/metadata")).StatusCode);
        var line = Assert.Single(f.Logs.Messages, l => l.StartsWith("Karu runtime starting"));
        Assert.Contains($"commit {RuntimeFactory.Commit}", line);
        Assert.Contains("data source postgres, dialect postgresql", line);
    }
}
