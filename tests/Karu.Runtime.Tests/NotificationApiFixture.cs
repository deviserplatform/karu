using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Notifications;
using Karu.Data.Platform;
using Karu.Data.PostgreSql;
using Karu.Data.Sqlite;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>A migrated copy of fixtures/notifications-inbox on SQLite or a fresh PostgreSQL schema. Rows are seeded with
/// <see cref="NotificationStore"/>; the fixture owns its temp folder, schema and connection variable.</summary>
internal sealed class NotificationApiFixture : IDisposable
{
    public static readonly DateTime At = new(2026, 11, 11, 10, 0, 0, 123, DateTimeKind.Utc);
    private readonly PgSchema? _schema;
    private readonly string _variable = TestSupport.NewConnectionVariable();
    public string Root { get; }
    public IDialectProvider Provider { get; }
    public bool Postgres => _schema is not null;
    public string Feature => Path.Combine(Root, "features/catalogue/catalogue.app.yaml");

    public NotificationApiFixture(bool postgres)
    {
        if (postgres) _schema = new PgSchema();
        Root = TestSupport.CopyFixture("notifications-inbox", root =>
        {
            if (!postgres) return;
            var sources = Path.Combine(root, "infra/datasources.yaml");
            File.WriteAllText(sources, File.ReadAllText(sources).Replace("KARU_POSTGRES_CONNECTION", _variable));
        });
        Provider = postgres ? new PostgreSqlProvider(_schema!.ConnectionString) : new SqliteProvider(TestSupport.DatabaseOf(Root));
        Provider.RegisterTypeHandlers();
        if (postgres) TestSupport.MigratePostgres(Root, _schema!.ConnectionString); else TestSupport.Migrate(Root);
    }

    public WebApplication Build() => RuntimeHost.Build(new(Root, DataSource: Postgres ? "postgres" : null),
        TestSupport.Development("--urls", "http://127.0.0.1:0"), b => b.ClearProviders(),
        name => name == _variable ? _schema?.ConnectionString : name == "KARU_MODEL_COMMIT" ? RuntimeFactory.Commit : null);

    public static HttpClient Client(WebApplication app) => new(new HttpClientHandler { UseCookies = true }) { BaseAddress = new(app.Urls.Single()) };

    public static async Task<HttpClient> SignedIn(WebApplication app, string user = "manager.dev")
    {
        var client = Client(app);
        using var response = await client.PostAsJsonAsync("/api/session", new { user });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return client;
    }

    public long UserId(string name = "manager.dev") => new PlatformUserStore(Provider).Find("dev:" + name)!.Id;

    public long Registry(string table, string column, string name, bool create)
    {
        using var c = Provider.Connections.Open();
        var id = c.QuerySingleOrDefault<long?>($"SELECT id FROM {table} WHERE {column} = @name", new { name });
        if (id is { } found) return found;
        Assert.True(create, $"{table} has no '{name}'");
        var sql = Provider.PlatformSql.Insert(new(Enum.GetValues<PlatformTable>().Single(t => PlatformNames.Name(t) == table), new Dictionary<string, object?> { [column] = name }));
        return c.QuerySingle<long>(sql.Sql, sql.Parameters);
    }

    /// <summary>Inserts one notification for <paramref name="recipient"/> (a dev user name); the registry rows of
    /// <paramref name="definition"/> and <paramref name="entity"/> are created when the model does not know them.</summary>
    public long Add(string recipient, string text, string definition = "Catalogue.ProductAwaitsApproval", string? entity = "Catalogue.Product",
        long? record = 7, DateTime? at = null, string key = "catalogue.notifications.productAwaitsApproval")
    {
        var definitionId = Registry("karu_notification_definition", "qualified_name", definition, create: true);
        long? entityId = entity is null ? null : Registry("karu_entity_type", "qualified_name", entity, create: true);
        var inApp = Registry("karu_notification_channel", "name", "inApp", create: false);
        using var c = Provider.Connections.Open(); using var t = c.BeginTransaction();
        var id = new NotificationStore(Provider).Insert(c, t, new(definitionId, UserId(recipient), entityId, entity is null ? null : record, key, text, at ?? At),
            [new(inApp, DeliveryStatus.Sent, 1, null, at ?? At)]);
        t.Commit();
        return id;
    }

    public (string? ReadAt, long Unread) Row(long id)
    {
        using var c = Provider.Connections.Open(); using var t = c.BeginTransaction();
        var row = new NotificationStore(Provider).Get(c, t, id)!;
        return (row.ReadAt is { } at ? at.ToString("O") : null, new NotificationStore(Provider).Unread(c, t, row.RecipientId));
    }

    public void ReplaceInFeature(string old, string next)
    {
        var text = File.ReadAllText(Feature); Assert.Contains(old, text); File.WriteAllText(Feature, text.Replace(old, next));
    }

    public void Dispose()
    {
        (Provider as IDisposable)?.Dispose(); _schema?.Dispose();
        try { Directory.Delete(Path.GetDirectoryName(Root)!, true); } catch (IOException) { }
    }
}
