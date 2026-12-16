using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Karu.Runtime.Tests;

/// <summary>
/// Runtime over a temp copy of fixtures/catalogue-ui whose <c>postgres</c> data source reads a per-test connection
/// variable, migrated into a fresh schema with the fixture's PostgreSQL scripts and started with
/// <c>--datasource postgres</c>. Disposing it stops the host and drops the schema.
/// </summary>
public sealed class PgUiRuntimeFactory : WebApplicationFactory<Program>
{
    private readonly PgSchema _schema;

    public string ModelFolder { get; }

    public PgUiRuntimeFactory()
    {
        var variable = TestSupport.NewConnectionVariable();
        // The fixture (a copy of the sample) already declares postgres; point it at this test's variable.
        ModelFolder = TestSupport.CopyFixture("catalogue-ui", m =>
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

    /// <summary>Runs one statement in the runtime's schema (e.g. a soft delete by hand).</summary>
    public void Sql(string sql) => _schema.Sql(sql);

    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.UseSetting("datasource", "postgres");

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        _schema.Dispose();
        try { Directory.Delete(Path.GetDirectoryName(ModelFolder)!, true); } catch (IOException) { }
    }
}

/// <summary>
/// Task 8.2: the list page, its user filters and the record-by-id endpoints give the same statuses and bodies on SQLite
/// and PostgreSQL (data-api: User filter results on every provider), over fixtures/catalogue-ui.
/// </summary>
public sealed class PostgresListPageApiTests
{
    [PostgresFact]
    public async Task Postgresql_list_pages_and_record_by_id_match_sqlite()
    {
        var sqlite = await ListPageApiCases.Run(false);
        var postgres = await ListPageApiCases.Run(true);

        Assert.Equal(sqlite.Count, postgres.Count);
        for (var i = 0; i < sqlite.Count; i++) Assert.Equal(sqlite[i], postgres[i]);

        // The scenario exercised what it claims (same expectations as ListPageApiTests and RecordByIdApiTests).
        ListPageApiCases.AssertSpotChecks(postgres);
    }
}
