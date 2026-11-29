using System.Data.Common;
using System.Net;
using System.Text;
using Dapper;
using Karu.Data.PostgreSql;
using Karu.Data.Sqlite;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>Runtime over a temp copy of fixtures/row-filters (SQLite, Development, captured logs).</summary>
public sealed class RowFilterRuntimeFactory() : LoggingRuntimeFactory("row-filters", ExtensionFixture.SourcesBeforeBuild);

/// <summary>Runtime over a temp copy of fixtures/row-filters-yaml (add-yaml-row-filters: a row filter in YAML, no extension
/// project; SQLite, Development, captured logs).</summary>
public sealed class RowFilterYamlRuntimeFactory() : LoggingRuntimeFactory("row-filters-yaml");

/// <summary>Runtime over a temp copy of fixtures/row-filters whose <c>postgres</c> data source reads a per-test connection
/// variable, migrated into a fresh schema and started in Development with <c>--datasource postgres</c>.</summary>
public sealed class PgRowFilterRuntimeFactory : WebApplicationFactory<Program>
{
    private readonly PgSchema _schema;

    public string ModelFolder { get; }
    public string ConnectionString => _schema.ConnectionString;

    public PgRowFilterRuntimeFactory(string fixture = "row-filters")
    {
        var variable = TestSupport.NewConnectionVariable();
        ModelFolder = TestSupport.CopyFixture(fixture, m =>
        {
            var file = Path.Combine(m, "infra", "datasources.yaml");
            var text = File.ReadAllText(file);
            Assert.Contains("KARU_POSTGRES_CONNECTION", text);
            File.WriteAllText(file, text.Replace("KARU_POSTGRES_CONNECTION", variable));
            if (fixture == "row-filters") ExtensionFixture.SourcesBeforeBuild(m);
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
        builder.UseSetting("datasource", "postgres");
        builder.UseEnvironment("Development");
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        _schema.Dispose();
        try { Directory.Delete(Path.GetDirectoryName(ModelFolder)!, true); } catch (IOException) { }
    }
}

/// <summary>The runtime of one provider, a cookie-per-request API client and read access to its database.</summary>
internal sealed class RfHarness : IDisposable
{
    public const string Sales = "sales.dev", Clerk = "clerk.dev", Manager = "manager.dev";

    private readonly IDisposable _factory;
    private readonly Func<DbConnection> _open;

    private readonly IDisposable? _provider;

    private RfHarness(IDisposable factory, CommandsApi api, Func<DbConnection> open, IDisposable? provider = null) =>
        (_factory, Api, _open, _provider) = (factory, api, open, provider);

    public CommandsApi Api { get; }
    public List<string> Transcript { get; } = [];

    public static RfHarness Start(bool postgres, bool yaml = false)
    {
        if (postgres)
        {
            var pg = yaml ? new PgRowFilterRuntimeFactory("row-filters-yaml") : new PgRowFilterRuntimeFactory();
            var provider = new PostgreSqlProvider(pg.ConnectionString); // one pool, closed with the harness
            return new(pg, CommandsApi.For(pg), () => provider.Connections.Open(), provider);
        }
        if (yaml)
        {
            var yamlFactory = new RowFilterYamlRuntimeFactory();
            return new(yamlFactory, CommandsApi.For(yamlFactory), () => new SqliteProvider(TestSupport.DatabaseOf(yamlFactory.ModelFolder)).Connections.Open());
        }
        var sqlite = new RowFilterRuntimeFactory();
        return new(sqlite, CommandsApi.For(sqlite), () => new SqliteProvider(TestSupport.DatabaseOf(sqlite.ModelFolder)).Connections.Open());
    }

    /// <summary>One request as <paramref name="user"/>; the exchange is added to <see cref="Transcript"/>.</summary>
    public async Task<Reply> Send(string name, HttpMethod method, string path, string user, object? body = null)
    {
        var reply = await Api.Send(method, path, user, body);
        Transcript.Add($"{name}: {(int)reply.Status} {reply.Text}");
        return reply;
    }

    public Task<Reply> Get(string name, string path, string user) => Send(name, HttpMethod.Get, path, user);

    public long Count(string sql)
    {
        using var connection = _open();
        return Convert.ToInt64(connection.ExecuteScalar(sql));
    }

    public List<string> Strings(string sql)
    {
        using var connection = _open();
        return [.. connection.Query(sql).Select(r => string.Join("|", ((IDictionary<string, object?>)r).Values.Select(v => Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture)))) ];
    }

    public void Execute(string sql)
    {
        using var connection = _open();
        connection.Execute(sql);
    }

    public void Dispose()
    {
        _provider?.Dispose();
        _factory.Dispose();
    }
}

/// <summary>
/// Add-conditions-audit-row-filter group 10 over fixtures/row-filters, on either provider (row-filters spec: "Filtered read
/// paths", "Order in the query", "Hidden records on writes", "Row filter failures", "Row filters on every provider").
/// Sales and Clerk callers are narrowed (no Draft product, no sku starting with HID); Manager sees everything.
/// </summary>
internal static class RowFilterApiCases
{
    private const string Products = "/api/data/catalogue/Product";

    public static async Task Run(bool postgres, Func<RfHarness, Task> body)
    {
        using var harness = RfHarness.Start(postgres);
        await body(harness);
    }

    private static async Task<long> Product(RfHarness h, string sku, bool active)
    {
        var created = await h.Send("create " + sku, HttpMethod.Post, Products, RfHarness.Manager, new { sku, name = "Name of " + sku });
        Assert.Equal(HttpStatusCode.Created, created.Status);
        var id = created.Body.GetProperty("id").GetInt64();
        if (active)
            Assert.Equal(HttpStatusCode.OK, (await h.Send("publish " + sku, HttpMethod.Post, $"/api/command/catalogue/PublishProduct/{id}", RfHarness.Manager)).Status);
        return id;
    }

    /// <summary>Two Draft products and three Active ones; returns the ids (drafts first).</summary>
    private static async Task<(long[] Drafts, long[] Actives)> Seed(RfHarness h)
    {
        var drafts = new[] { await Product(h, "DRAFT-1", false), await Product(h, "DRAFT-2", false) };
        var actives = new[] { await Product(h, "ACT-1", true), await Product(h, "ACT-2", true), await Product(h, "ACT-3", true) };
        return (drafts, actives);
    }

    private static string[] Values(Reply r, string property) =>
        [.. r.Body.GetProperty("items").EnumerateArray().Select(i => i.GetProperty(property).ToString())];

    private static int Total(Reply r) => r.Body.GetProperty("total").GetInt32();

    private static string ErrorCode(Reply r) => r.SingleError().GetProperty("code").GetString()!;

    // ---- 10.1 reads -----------------------------------------------------------------------------------------------

    /// <summary>"Sales list and total": the entity list, the list page and the named query show the three Active products
    /// and total 3 to Sales; Manager gets all five. A page smaller than the result keeps the filtered total.</summary>
    public static Task SalesListAndTotal(bool postgres) => Run(postgres, async h =>
    {
        await Seed(h);
        foreach (var (path, property) in new[]
        {
            (Products, "sku"), ("/api/list/catalogue/ProductList", "sku"), ("/api/query/catalogue/AllProducts", "sku"),
        })
        {
            var sales = await h.Get("sales " + path, path + "?sort=sku", RfHarness.Sales);
            Assert.Equal(HttpStatusCode.OK, sales.Status);
            Assert.Equal(["ACT-1", "ACT-2", "ACT-3"], Values(sales, property));
            Assert.Equal(3, Total(sales));

            var clerk = await h.Get("clerk " + path, path + "?sort=sku", RfHarness.Clerk);
            Assert.Equal(["ACT-1", "ACT-2", "ACT-3"], Values(clerk, property));

            var manager = await h.Get("manager " + path, path + "?sort=sku", RfHarness.Manager);
            Assert.Equal(["ACT-1", "ACT-2", "ACT-3", "DRAFT-1", "DRAFT-2"], Values(manager, property));
            Assert.Equal(5, Total(manager));

            var paged = await h.Get("sales paged " + path, path + "?sort=sku&size=2&page=2", RfHarness.Sales);
            Assert.Equal(["ACT-3"], Values(paged, property));
            Assert.Equal(3, Total(paged));
        }

        // The filtered entity's action hints and the unfiltered Brand list are not narrowed.
        Assert.Equal(HttpStatusCode.Created, (await h.Send("brand", HttpMethod.Post, "/api/data/catalogue/Brand", RfHarness.Manager, new { name = "Acme" })).Status);
        var brands = await h.Get("sales brands", "/api/data/catalogue/Brand", RfHarness.Sales);
        Assert.Equal(["Acme"], Values(brands, "name"));
        Assert.Equal(1, Total(brands));
    });

    /// <summary>"Sales lookup": only the Active products are offered; Manager sees all; the lookup total follows the filter.</summary>
    public static Task SalesLookup(bool postgres) => Run(postgres, async h =>
    {
        await Seed(h);
        var sales = await h.Get("sales lookup", "/api/lookup/catalogue/Product", RfHarness.Sales);
        Assert.Equal(HttpStatusCode.OK, sales.Status);
        Assert.Equal(3, Total(sales));
        Assert.Equal(["Name of ACT-1", "Name of ACT-2", "Name of ACT-3"], Values(sales, "display").Order().ToArray());

        var searched = await h.Get("sales lookup q", "/api/lookup/catalogue/Product?q=DRAFT", RfHarness.Sales);
        Assert.Empty(searched.Body.GetProperty("items").EnumerateArray());
        Assert.Equal(0, Total(searched));

        var manager = await h.Get("manager lookup", "/api/lookup/catalogue/Product", RfHarness.Manager);
        Assert.Equal(5, Total(manager));
        Assert.Equal(5, manager.Body.GetProperty("items").GetArrayLength());
    });

    /// <summary>"Hidden record by id": 404 as for a missing record (same body shape), 200 for Manager and for a visible record.</summary>
    public static Task HiddenRecordById(bool postgres) => Run(postgres, async h =>
    {
        var (drafts, actives) = await Seed(h);
        var hidden = await h.Get("sales hidden", $"{Products}/{drafts[0]}", RfHarness.Sales);
        var missing = await h.Get("sales missing", $"{Products}/9999", RfHarness.Sales);
        Assert.Equal(HttpStatusCode.NotFound, hidden.Status);
        Assert.Equal($"catalogue/Product {drafts[0]} was not found.", hidden.Error(HttpStatusCode.NotFound, "notFound"));
        Assert.Equal(hidden.Text.Replace(drafts[0].ToString(), "9999"), missing.Text);

        Assert.Equal(HttpStatusCode.OK, (await h.Get("manager sees it", $"{Products}/{drafts[0]}", RfHarness.Manager)).Status);
        var visible = await h.Get("sales visible", $"{Products}/{actives[0]}", RfHarness.Sales);
        Assert.Equal(HttpStatusCode.OK, visible.Status);
        Assert.Equal("ACT-1", visible.Body.GetProperty("sku").GetString());
    });

    /// <summary>"View cannot widen": the Draft view shows Sales nothing (total 0); the Active view shows the three; Manager's
    /// Draft view still has the two drafts. A user filter cannot widen it either.</summary>
    public static Task ViewCannotWiden(bool postgres) => Run(postgres, async h =>
    {
        await Seed(h);
        var list = "/api/list/catalogue/ProductList";
        var draft = await h.Get("sales draft view", list + "?view=DraftProducts", RfHarness.Sales);
        Assert.Equal(HttpStatusCode.OK, draft.Status);
        Assert.Empty(draft.Body.GetProperty("items").EnumerateArray());
        Assert.Equal(0, Total(draft));

        var active = await h.Get("sales active view", list + "?view=ActiveProducts&sort=sku", RfHarness.Sales);
        Assert.Equal(["ACT-1", "ACT-2", "ACT-3"], Values(active, "sku"));
        Assert.Equal(3, Total(active));

        var userFilter = await h.Get("sales user filter", list + "?f=status:eq:Draft", RfHarness.Sales);
        Assert.Equal(HttpStatusCode.OK, userFilter.Status);
        Assert.Equal(0, Total(userFilter));

        var manager = await h.Get("manager draft view", list + "?view=DraftProducts&sort=sku", RfHarness.Manager);
        Assert.Equal(["DRAFT-1", "DRAFT-2"], Values(manager, "sku"));
        Assert.Equal(2, Total(manager));
    });

    // ---- 10.2 writes ----------------------------------------------------------------------------------------------

    private static (string Rows, long Audit) Snapshot(RfHarness h) =>
        (string.Join(";", h.Strings("SELECT id, sku, name, status, COALESCE(CAST(deleted_at AS TEXT), '-') FROM catalogue_product ORDER BY id")),
            h.Count("SELECT COUNT(*) FROM karu_audit_entry"));

    /// <summary>"Hidden record on update, delete and command": 404 bodies equal to a missing record's, the record and the audit
    /// trail unchanged; the same requests on a visible record succeed.</summary>
    public static Task HiddenRecordOnUpdateDeleteAndCommand(bool postgres) => Run(postgres, async h =>
    {
        var (drafts, actives) = await Seed(h);
        var hiddenId = drafts[0];
        var before = Snapshot(h);
        var put = new { sku = "CHANGED", name = "Changed" };

        var update = await h.Send("clerk update hidden", HttpMethod.Put, $"{Products}/{hiddenId}", RfHarness.Clerk, put);
        var updateMissing = await h.Send("clerk update missing", HttpMethod.Put, $"{Products}/9999", RfHarness.Clerk, put);
        Assert.Equal($"catalogue/Product {hiddenId} was not found.", update.Error(HttpStatusCode.NotFound, "notFound"));
        Assert.Equal(update.Text.Replace(hiddenId.ToString(), "9999"), updateMissing.Text);

        var delete = await h.Send("clerk delete hidden", HttpMethod.Delete, $"{Products}/{hiddenId}", RfHarness.Clerk);
        var deleteMissing = await h.Send("clerk delete missing", HttpMethod.Delete, $"{Products}/9999", RfHarness.Clerk);
        delete.Error(HttpStatusCode.NotFound, "notFound");
        Assert.Equal(delete.Text.Replace(hiddenId.ToString(), "9999"), deleteMissing.Text);

        var command = await h.Send("clerk command hidden", HttpMethod.Post, $"/api/command/catalogue/PublishProduct/{hiddenId}", RfHarness.Clerk);
        var commandMissing = await h.Send("clerk command missing", HttpMethod.Post, "/api/command/catalogue/PublishProduct/9999", RfHarness.Clerk);
        Assert.Equal($"Product {hiddenId} was not found.", command.Error(HttpStatusCode.NotFound, "notFound"));
        Assert.Equal(command.Text.Replace(hiddenId.ToString(), "9999"), commandMissing.Text);

        Assert.Equal(before, Snapshot(h));

        // Manager's filter is empty: the same record can be changed.
        Assert.Equal(HttpStatusCode.OK, (await h.Send("manager update", HttpMethod.Put, $"{Products}/{hiddenId}", RfHarness.Manager, put)).Status);
        Assert.NotEqual(before, Snapshot(h));

        // A visible record: update, command and delete work for Clerk.
        var activeId = actives[0];
        Assert.Equal(HttpStatusCode.OK, (await h.Send("clerk update visible", HttpMethod.Put, $"{Products}/{activeId}", RfHarness.Clerk, new { sku = "ACT-1", name = "Renamed" })).Status);
        Assert.Equal("Discontinued", (await h.Send("clerk command visible", HttpMethod.Post, $"/api/command/catalogue/DiscontinueProduct/{activeId}", RfHarness.Clerk)).Body.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await h.Send("clerk delete visible", HttpMethod.Delete, $"{Products}/{actives[1]}", RfHarness.Clerk)).Status);
    });

    /// <summary>"Permission before visibility": Sales may not update, delete or publish, so a hidden record answers 403, not 404.</summary>
    public static Task PermissionBeforeVisibility(bool postgres) => Run(postgres, async h =>
    {
        var (drafts, _) = await Seed(h);
        var before = Snapshot(h);
        var update = await h.Send("sales update", HttpMethod.Put, $"{Products}/{drafts[0]}", RfHarness.Sales, new { sku = "X", name = "X" });
        Assert.Equal("Your roles do not allow update on Product.", update.Error(HttpStatusCode.Forbidden, "forbidden"));
        var delete = await h.Send("sales delete", HttpMethod.Delete, $"{Products}/{drafts[0]}", RfHarness.Sales);
        Assert.Equal("Your roles do not allow delete on Product.", delete.Error(HttpStatusCode.Forbidden, "forbidden"));
        var command = await h.Send("sales command", HttpMethod.Post, $"/api/command/catalogue/PublishProduct/{drafts[0]}", RfHarness.Sales);
        Assert.Equal("Your roles do not allow Publish product on Product.", command.Error(HttpStatusCode.Forbidden, "forbidden"));
        Assert.Equal(before, Snapshot(h));
    });

    /// <summary>Create and the read-back of create and update are not filtered: Clerk creates a Draft product and gets it back,
    /// then cannot read it; an update that makes a visible record hidden still returns it.</summary>
    public static Task CreateAndReadBackAreNotFiltered(bool postgres) => Run(postgres, async h =>
    {
        var (_, actives) = await Seed(h);
        var created = await h.Send("clerk create", HttpMethod.Post, Products, RfHarness.Clerk, new { sku = "DRAFT-9", name = "Nine" });
        Assert.Equal(HttpStatusCode.Created, created.Status);
        Assert.Equal("Draft", created.Body.GetProperty("status").GetString());
        var id = created.Body.GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.NotFound, (await h.Get("clerk get created", $"{Products}/{id}", RfHarness.Clerk)).Status);

        var updated = await h.Send("clerk update to hidden", HttpMethod.Put, $"{Products}/{actives[0]}", RfHarness.Clerk, new { sku = "HID-1", name = "Now hidden" });
        Assert.Equal(HttpStatusCode.OK, updated.Status);
        Assert.Equal("HID-1", updated.Body.GetProperty("sku").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await h.Get("clerk get hidden", $"{Products}/{actives[0]}", RfHarness.Clerk)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await h.Send("clerk update again", HttpMethod.Put, $"{Products}/{actives[0]}", RfHarness.Clerk, new { sku = "ACT-1", name = "Back" })).Status);
        Assert.Equal("HID-1", h.Strings($"SELECT sku FROM catalogue_product WHERE id = {actives[0]}").Single());
    });

    // ---- 10.3 failures --------------------------------------------------------------------------------------------

    /// <summary>"Throwing filter" and "Unknown field": every read and write path answers 500 extensionFailed naming the contract,
    /// with no rows, though the table holds rows.</summary>
    public static Task FailingFilters(bool postgres) => Run(postgres, async h =>
    {
        Assert.Equal(HttpStatusCode.Created, (await h.Send("create note", HttpMethod.Post, "/api/data/catalogue/Note", RfHarness.Manager, new { text = "secret" })).Status);
        Assert.Equal(HttpStatusCode.Created, (await h.Send("create ticket", HttpMethod.Post, "/api/data/catalogue/Ticket", RfHarness.Manager, new { title = "t" })).Status);

        foreach (var (path, contract) in new[]
        {
            ("/api/data/catalogue/Note", "Catalogue.ThrowingFilter"), ("/api/data/catalogue/Note/1", "Catalogue.ThrowingFilter"),
            ("/api/list/catalogue/NoteList", "Catalogue.ThrowingFilter"), ("/api/query/catalogue/AllNotes", "Catalogue.ThrowingFilter"),
            ("/api/lookup/catalogue/Note", "Catalogue.ThrowingFilter"),
            ("/api/lookup/catalogue/Ticket", "Catalogue.UnknownFieldFilter"), ("/api/data/catalogue/Ticket", "Catalogue.UnknownFieldFilter"),
            ("/api/data/catalogue/Ticket/1", "Catalogue.UnknownFieldFilter"),
        })
        {
            var reply = await h.Get("fails " + path, path, RfHarness.Manager);
            Assert.Equal(HttpStatusCode.InternalServerError, reply.Status);
            Assert.Equal("extensionFailed", ErrorCode(reply));
            Assert.Contains(contract, reply.SingleError().GetProperty("message").GetString());
            Assert.False(reply.Body.TryGetProperty("items", out _));
            Assert.DoesNotContain("secret", reply.Text);
        }
    });

    // ---- providers ------------------------------------------------------------------------------------------------

    /// <summary>"Same rows": a fixed sequence of filtered reads and refused writes, recorded as status and body text.</summary>
    public static async Task<string> TranscriptOf(bool postgres)
    {
        using var h = RfHarness.Start(postgres);
        var (drafts, actives) = await Seed(h);
        foreach (var user in new[] { RfHarness.Sales, RfHarness.Clerk, RfHarness.Manager })
        {
            await h.Get($"{user} list", Products + "?sort=sku", user);
            await h.Get($"{user} page", "/api/list/catalogue/ProductList?sort=sku&size=2&page=2", user);
            await h.Get($"{user} draft view", "/api/list/catalogue/ProductList?view=DraftProducts", user);
            await h.Get($"{user} query", "/api/query/catalogue/AllProducts?sort=sku", user);
            await h.Get($"{user} lookup", "/api/lookup/catalogue/Product", user);
            await h.Get($"{user} lookup q", "/api/lookup/catalogue/Product?q=ACT", user);
            await h.Get($"{user} draft by id", $"{Products}/{drafts[0]}", user);
            await h.Get($"{user} active by id", $"{Products}/{actives[0]}", user);
        }
        await h.Send("clerk update hidden", HttpMethod.Put, $"{Products}/{drafts[1]}", RfHarness.Clerk, new { sku = "Z", name = "Z" });
        await h.Send("clerk delete hidden", HttpMethod.Delete, $"{Products}/{drafts[1]}", RfHarness.Clerk);
        await h.Send("clerk command hidden", HttpMethod.Post, $"/api/command/catalogue/PublishProduct/{drafts[1]}", RfHarness.Clerk);
        await h.Get("manager note", "/api/data/catalogue/Note", RfHarness.Manager);
        var text = new StringBuilder();
        foreach (var line in h.Transcript) text.AppendLine(line);
        return text.ToString();
    }
}

public sealed class RowFilterApiTests
{
    [Fact] public Task Sales_list_and_total() => RowFilterApiCases.SalesListAndTotal(false);
    [Fact] public Task Sales_lookup() => RowFilterApiCases.SalesLookup(false);
    [Fact] public Task Hidden_record_by_id() => RowFilterApiCases.HiddenRecordById(false);
    [Fact] public Task View_cannot_widen() => RowFilterApiCases.ViewCannotWiden(false);
    [Fact] public Task Hidden_record_on_update_delete_and_command() => RowFilterApiCases.HiddenRecordOnUpdateDeleteAndCommand(false);
    [Fact] public Task Permission_before_visibility() => RowFilterApiCases.PermissionBeforeVisibility(false);
    [Fact] public Task Create_and_read_back_are_not_filtered() => RowFilterApiCases.CreateAndReadBackAreNotFiltered(false);
    [Fact] public Task Throwing_filter_and_unknown_field() => RowFilterApiCases.FailingFilters(false);
}
