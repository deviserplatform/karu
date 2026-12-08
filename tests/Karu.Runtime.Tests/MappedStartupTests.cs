using System.Net;
using System.Text.Json;
using Karu.Data.PostgreSql;
using Microsoft.AspNetCore.Builder;
using Karu.Data.Sqlite;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>Startup with mapped entities (add-storage-mapping 11.2, 11.3; schema-migrations "Legacy sample starts without
/// migrations", "Managed entity without migrations"; mapped-schema-check "Startup on a broken mapping", "Startup with
/// warnings", "Pilot model has nothing to check"). Runs on temp copies of <c>samples/legacy-orders</c> whose SQLite
/// databases are built from its fixture script.</summary>
public sealed class MappedStartupTests
{
    private const string Variable = "KARU_POSTGRES_CONNECTION";

    private static Func<string, string?> Env(params (string Name, string? Value)[] vars) =>
        n => n == "KARU_MODEL_COMMIT" ? RuntimeFactory.Commit : vars.FirstOrDefault(v => v.Name == n).Value;

    private static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }

    private static string Fixture(string name) => File.ReadAllText(Path.Combine(TestSupport.RepoRoot, "samples", "legacy-orders", "fixtures", name));

    /// <summary>A copy of the sample with its SQLite database built from <paramref name="script"/> (the fixture by default).</summary>
    private static string LegacyOrders(Func<string, string>? script = null, string? after = null)
    {
        var root = Path.Combine(TestSupport.NewTempDir(), "legacy-orders");
        CopyDir(Path.Combine(TestSupport.RepoRoot, "samples", "legacy-orders"), root);
        Directory.CreateDirectory(Path.Combine(root, "data"));
        ExecuteSql(new SqliteProvider(Path.Combine(root, "data", "legacy-orders.db")).Connections.Open(), (script ?? (s => s))(Fixture("sqlite.sql")) + (after ?? ""));
        return root;
    }

    private static void ExecuteSql(System.Data.Common.DbConnection connection, string sql)
    {
        using (connection)
        using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }
    }

    private static RuntimeStartupException Fails(string root, int code, params (string, string?)[] env)
    {
        var ex = Assert.Throws<RuntimeStartupException>(() => RuntimeHost.Build(new RuntimeOptions(root), TestSupport.Development("--urls", "http://127.0.0.1:0"), null, Env(env)));
        Assert.True(code == ex.ExitCode, $"exit {ex.ExitCode}: {ex.Message}");
        return ex;
    }

    private static async Task<JsonDocument> Get(WebApplication app, string path, CapturingLoggerProvider? logs = null)
    {
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        using var client = await TestSupport.SignIn(new HttpClient { BaseAddress = new Uri(address) }, "clerk.dev");
        var response = await client.GetAsync(path);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode}: {body} {string.Join('\n', logs?.Messages ?? [])}");
        return JsonDocument.Parse(body);
    }

    [Fact]
    public async Task Legacy_sample_starts_without_a_migrations_folder_and_creates_none()
    {
        var root = LegacyOrders();
        var logs = new CapturingLoggerProvider();
        await using var app = RuntimeHost.Build(new RuntimeOptions(root), TestSupport.Development("--urls", "http://127.0.0.1:0"), b => b.AddProvider(logs), Env());
        await app.StartAsync();
        try
        {
            Assert.False(Directory.Exists(Path.Combine(root, "migrations")));
            // Record reads need the group 10 serialization; the metadata answers from the model alone.
            using var metadata = await Get(app, "/api/metadata", logs);
            Assert.DoesNotContain(logs.Messages, m => m.StartsWith("warning ", StringComparison.Ordinal) || m.StartsWith("error ", StringComparison.Ordinal));
        }
        finally
        {
            await app.StopAsync();
        }
        Assert.False(Directory.Exists(Path.Combine(root, "migrations")));
    }

    [Fact]
    public void Startup_on_a_broken_mapping_exits_3_naming_the_entity_and_the_table()
    {
        var root = LegacyOrders(after: "\nDROP VIEW product_sales;\nDROP TABLE order_items;\n");
        var ex = Fails(root, 3);
        var line = Assert.Single(ex.Messages, m => m.Contains("Sales.OrderItem", StringComparison.Ordinal));
        Assert.StartsWith("error ", line);
        Assert.Contains("order_items", line);
        Assert.False(Directory.Exists(Path.Combine(root, "migrations")));
    }

    [Fact]
    public void Startup_prints_every_error_of_the_check()
    {
        var root = LegacyOrders(after: "\nDROP VIEW product_sales;\nALTER TABLE \"Orders\" DROP COLUMN \"ShipCity\";\n");
        var ex = Fails(root, 3);
        Assert.Contains(ex.Messages, m => m.Contains("Orders.ShipCity", StringComparison.Ordinal) && m.StartsWith("error ", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Startup_with_a_missing_foreign_key_serves_and_logs_a_warning_naming_the_reference()
    {
        var root = LegacyOrders(sql => sql.Replace("order_id      INTEGER NOT NULL REFERENCES \"Orders\" (\"OrderID\"),", "order_id      INTEGER NOT NULL,", StringComparison.Ordinal));
        var logs = new CapturingLoggerProvider();
        await using var app = RuntimeHost.Build(new RuntimeOptions(root), TestSupport.Development("--urls", "http://127.0.0.1:0"), b => b.AddProvider(logs), Env());
        await app.StartAsync();
        try
        {
            using var metadata = await Get(app, "/api/metadata", logs);
            var warning = Assert.Single(logs.Messages, m => m.StartsWith("warning ", StringComparison.Ordinal));
            Assert.Contains("reference order", warning);
            Assert.Contains("order_items", warning);
        }
        finally
        {
            await app.StopAsync();
        }
    }

    [Fact]
    public void A_managed_entity_without_migrations_exits_3_telling_the_author_to_add_them()
    {
        var root = LegacyOrders();
        var model = Path.Combine(root, "features", "sales", "sales.app.yaml");
        var text = File.ReadAllText(model);
        File.WriteAllText(model, text.Replace("\nentities:\n", "\nentities:\n  Note:\n    fields:\n      text: { type: string, max: 100 }\n"));
        var ex = Fails(root, 3);
        Assert.Contains(ex.Messages, m => m.Contains("karu migrations add", StringComparison.Ordinal));
        Assert.False(Directory.Exists(Path.Combine(root, "migrations")));
    }

    [Fact]
    public async Task A_model_without_mapped_entities_starts_as_before()
    {
        var model = TestSupport.CopyFixture("catalogue-refs");
        TestSupport.Migrate(model);
        var logs = new CapturingLoggerProvider();
        await using var app = RuntimeHost.Build(new RuntimeOptions(model), TestSupport.Development("--urls", "http://127.0.0.1:0"), b => b.AddProvider(logs), Env());
        await app.StartAsync();
        try
        {
            Assert.DoesNotContain(logs.Messages, m => m.StartsWith("warning ", StringComparison.Ordinal) || m.StartsWith("note ", StringComparison.Ordinal));
        }
        finally
        {
            await app.StopAsync();
        }
    }

    [PostgresFact]
    public async Task Legacy_sample_starts_on_a_postgresql_data_source()
    {
        var root = Path.Combine(TestSupport.NewTempDir(), "legacy-orders");
        CopyDir(Path.Combine(TestSupport.RepoRoot, "samples", "legacy-orders"), root);
        using var schema = new PgSchema();
        // The sample sets platformSchema: karu_platform; the copy uses a schema of its own so that no test shares it.
        var platform = schema.Name + "_karu";
        var datasources = Path.Combine(root, "infra", "datasources.yaml");
        var text = File.ReadAllText(datasources);
        Assert.Contains("platformSchema: karu_platform", text);
        File.WriteAllText(datasources, text.Replace("platformSchema: karu_platform", "platformSchema: " + platform, StringComparison.Ordinal));
        try
        {
            ExecuteSql(new PostgreSqlProvider(schema.ConnectionString).Connections.Open(), Fixture("postgresql.sql"));
            await using var app = RuntimeHost.Build(new RuntimeOptions(root, DataSource: "postgres"), TestSupport.Development("--urls", "http://127.0.0.1:0"), null,
                Env((Variable, schema.ConnectionString)));
            await app.StartAsync();
            try
            {
                using var metadata = await Get(app, "/api/metadata");
                Assert.False(Directory.Exists(Path.Combine(root, "migrations")));
            }
            finally
            {
                await app.StopAsync();
            }
        }
        finally
        {
            using var admin = new PostgreSqlProvider(PgSchema.ServerConnectionString);
            using var c = admin.Connections.Open();
            Dapper.SqlMapper.Execute(c, $"DROP SCHEMA IF EXISTS \"{platform}\" CASCADE");
        }
    }
}
