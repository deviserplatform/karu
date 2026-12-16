using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Karu.Runtime.Tests;

/// <summary>
/// Runtime over a temp copy of fixtures/catalogue-commands with a <c>postgres</c> data source, migrated into a fresh
/// schema, started with <c>--datasource postgres</c> in Development. Disposing it stops the host and drops the schema.
/// </summary>
public sealed class PgCommandsRuntimeFactory : WebApplicationFactory<Program>
{
    private readonly PgSchema _schema;

    public string ModelFolder { get; }

    public PgCommandsRuntimeFactory()
    {
        var variable = TestSupport.NewConnectionVariable();
        ModelFolder = TestSupport.CopyFixture("catalogue-commands", m =>
        {
            // The fixture's own postgres entry reads KARU_POSTGRES_CONNECTION; this one reads a variable of its own.
            File.WriteAllText(Path.Combine(m, "infra", "datasources.yaml"), "default: { dialect: sqlite, file: data/backoffice.db }\n");
            TestSupport.AddPostgresDataSource(m, variable);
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
        builder.UseEnvironment("Development");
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
/// Task 12.4: the command, delete and <c>_actions</c> endpoints give the same statuses and bodies on SQLite and
/// PostgreSQL (spec commands "Same command results on every provider"); the scenario is in <see cref="CommandApiCases"/>.
/// </summary>
public sealed class PostgresCommandApiTests
{
    [PostgresFact]
    public async Task Command_results_match_on_SQLite_and_PostgreSQL()
    {
        var sqlite = await CommandApiCases.Run(false);
        var postgres = await CommandApiCases.Run(true);

        Assert.Equal(sqlite.Count, postgres.Count);
        for (var i = 0; i < sqlite.Count; i++) Assert.Equal(sqlite[i], postgres[i]);

        CommandApiCases.AssertSpotChecks(postgres);
    }

    [PostgresFact]
    public Task Access_checks_come_before_the_lookup() => CommandApiCases.AccessChecksComeBeforeTheLookup(true);
}
