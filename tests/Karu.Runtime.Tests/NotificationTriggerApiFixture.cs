using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.PostgreSql;
using Karu.Data.Sqlite;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>One notification row as the tests read it straight from the platform tables.</summary>
internal sealed record NotificationRow(string Definition, string Recipient, string? Entity, long? RecordId, string Key, string Text);

/// <summary>
/// add-notifications group 7: a runtime over a temp copy of fixtures/notifications (never the shared sample), migrated on
/// SQLite or on a PostgreSQL schema of its own. Notifications are read directly from karu_notification (the API of group 8
/// is not used), on a fresh connection.
/// </summary>
internal sealed class NotificationTriggerApiFixture : IDisposable
{
    private readonly PgSchema? schema;
    private readonly string connectionVariable = TestSupport.NewConnectionVariable();
    public string Root { get; }
    public IDialectProvider Provider { get; }
    public bool Postgres => schema is not null;

    public NotificationTriggerApiFixture(bool postgres)
    {
        if (postgres) schema = new PgSchema();
        Root = TestSupport.CopyFixture("notifications", root =>
        {
            ExtensionFixture.SourcesBeforeBuild(root);
            if (postgres) TestSupport.AddPostgresDataSource(root, connectionVariable);
        });
        Provider = postgres ? new PostgreSqlProvider(schema!.ConnectionString) : new SqliteProvider(TestSupport.DatabaseOf(Root));
        Provider.RegisterTypeHandlers();
        if (postgres) TestSupport.MigratePostgres(Root, schema!.ConnectionString); else TestSupport.Migrate(Root);
    }

    public WebApplication Build() => RuntimeHost.Build(new(Root, DataSource: Postgres ? "postgres" : null),
        TestSupport.Development("--urls", "http://127.0.0.1:0"), b => b.ClearProviders(),
        name => name == connectionVariable ? schema?.ConnectionString : name == "KARU_MODEL_COMMIT" ? RuntimeFactory.Commit : null);

    public static HttpClient Client(WebApplication app) => new(new HttpClientHandler { UseCookies = true }) { BaseAddress = new(app.Urls.Single()) };

    /// <summary>A client signed in as <paramref name="user"/> (which persists the user on first sign-in).</summary>
    public static async Task<HttpClient> SignedIn(WebApplication app, string user) => await TestSupport.SignIn(Client(app), user);

    public static async Task<JsonElement> Json(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();

    public static async Task<long> CreateProduct(HttpClient client, string sku, string name = "Lamp")
    {
        using var r = await client.PostAsJsonAsync("/api/data/catalogue/Product", new { sku, name, price = 10.5m });
        Assert.True(r.StatusCode == HttpStatusCode.Created, $"{(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        return (await Json(r)).GetProperty("id").GetInt64();
    }

    public static Task<HttpResponseMessage> Command(HttpClient client, string command, long id, object? body = null) =>
        client.PostAsJsonAsync($"/api/command/catalogue/{command}/{id}", body ?? new { });

    /// <summary>Decides the signed-in client's pending assignment on product <paramref name="productId"/>.</summary>
    public static async Task<HttpResponseMessage> Decide(HttpClient client, long productId, string decision = "Approved")
    {
        using var list = await client.GetAsync("/api/approvals/pending?size=100");
        var page = await Json(list);
        Assert.True(list.StatusCode == HttpStatusCode.OK, page.GetRawText());
        var item = page.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("recordId").GetInt64() == productId);
        return await client.PostAsJsonAsync($"/api/approvals/{item.GetProperty("assignmentId").GetInt64()}/decision", new { decision, comment = "ok" });
    }

    public List<NotificationRow> Notifications()
    {
        using var c = Provider.Connections.Open();
        return c.Query<(string Definition, string Recipient, string? Entity, long? RecordId, string Key, string Text)>(
            "SELECT d.qualified_name, u.subject, e.qualified_name, n.record_key, n.message_key, n.message_text FROM karu_notification n " +
            "JOIN karu_notification_definition d ON d.id = n.definition_id JOIN karu_user u ON u.id = n.recipient_id " +
            "LEFT JOIN karu_entity_type e ON e.id = n.entity_type_id ORDER BY n.id")
            .Select(r => new NotificationRow(r.Definition.Replace("Catalogue.", ""), r.Recipient.Replace("dev:", ""), r.Entity, r.RecordId, r.Key, r.Text)).ToList();
    }

    public List<string> Lines() => Notifications().Select(n => $"{n.Definition} → {n.Recipient}: {n.Text}").ToList();

    public long Count(string table)
    {
        using var c = Provider.Connections.Open();
        return Convert.ToInt64(c.ExecuteScalar($"SELECT COUNT(*) FROM {table}"));
    }

    public string Scalar(string sql)
    {
        using var c = Provider.Connections.Open();
        return Convert.ToString(c.ExecuteScalar(sql), System.Globalization.CultureInfo.InvariantCulture)!;
    }

    /// <summary>Makes every insert into karu_notification fail in the database.</summary>
    public void InstallInsertFailure()
    {
        using var c = Provider.Connections.Open();
        c.Execute(Postgres
            ? "CREATE FUNCTION fail_notification_fn() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'private injected notification'; END; $$; CREATE TRIGGER fail_notification BEFORE INSERT ON karu_notification FOR EACH ROW EXECUTE FUNCTION fail_notification_fn();"
            : "CREATE TRIGGER fail_notification BEFORE INSERT ON karu_notification BEGIN SELECT RAISE(ABORT,'private injected notification'); END;");
    }

    public void Dispose()
    {
        (Provider as IDisposable)?.Dispose(); schema?.Dispose();
        try { Directory.Delete(Path.GetDirectoryName(Root)!, true); } catch (IOException) { }
    }
}
