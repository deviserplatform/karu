using System.Net;
using System.Text;

namespace Karu.Runtime.Tests;

/// <summary>
/// add-yaml-row-filters group 1 over fixtures/row-filters-yaml, on either provider (row-filters spec "YAML row filters on
/// reads and writes"): Product has <c>rowFilter: { where: { status: Active }, staff: [CatalogueManager, Admin] }</c> and the
/// model has no extension project, so no invoker exists. Customer and Clerk see the Active products only; CatalogueManager
/// and Admin see everything.
/// </summary>
internal static class RowFilterYamlApiCases
{
    private const string Products = "/api/data/catalogue/Product";
    private const string Customer = "customer.dev", Clerk = "clerk.dev", Manager = "manager.dev", Admin = "admin.dev";

    private static async Task Run(bool postgres, Func<RfHarness, Task> body)
    {
        using var harness = RfHarness.Start(postgres, yaml: true);
        await body(harness);
    }

    private static async Task<long> Product(RfHarness h, string sku, bool active)
    {
        var created = await h.Send("create " + sku, HttpMethod.Post, Products, Manager, new { sku, name = "Name of " + sku });
        Assert.Equal(HttpStatusCode.Created, created.Status);
        var id = created.Body.GetProperty("id").GetInt64();
        if (active)
            Assert.Equal(HttpStatusCode.OK, (await h.Send("publish " + sku, HttpMethod.Post, $"/api/command/catalogue/PublishProduct/{id}", Manager)).Status);
        return id;
    }

    /// <summary>One Draft and two Active products; returns the ids (draft first).</summary>
    private static async Task<(long Draft, long[] Actives)> Seed(RfHarness h) =>
        (await Product(h, "DRAFT-1", false), [await Product(h, "ACT-1", true), await Product(h, "ACT-2", true)]);

    private static string[] Values(Reply r, string property) =>
        [.. r.Body.GetProperty("items").EnumerateArray().Select(i => i.GetProperty(property).ToString())];

    private static int Total(Reply r) => r.Body.GetProperty("total").GetInt32();

    /// <summary>"Customer sees active products only": list, list page, named query and lookup hold the two Active products
    /// with total 2; the Draft product by id is 404 with the body of a missing record; an Active one is 200.</summary>
    public static Task CustomerSeesActiveProductsOnly(bool postgres) => Run(postgres, async h =>
    {
        var (draft, actives) = await Seed(h);
        foreach (var (path, property) in new[] { (Products, "sku"), ("/api/list/catalogue/ProductList", "sku"), ("/api/query/catalogue/AllProducts", "sku") })
            foreach (var user in new[] { Customer, Clerk })
            {
                var reply = await h.Get($"{user} {path}", path + "?sort=sku", user);
                Assert.Equal(HttpStatusCode.OK, reply.Status);
                Assert.Equal(["ACT-1", "ACT-2"], Values(reply, property));
                Assert.Equal(2, Total(reply));
            }

        var lookup = await h.Get("customer lookup", "/api/lookup/catalogue/Product", Customer);
        Assert.Equal(HttpStatusCode.OK, lookup.Status);
        Assert.Equal(["Name of ACT-1", "Name of ACT-2"], Values(lookup, "display").Order().ToArray());
        Assert.Equal(2, Total(lookup));
        var searched = await h.Get("customer lookup q", "/api/lookup/catalogue/Product?q=DRAFT", Customer);
        Assert.Empty(searched.Body.GetProperty("items").EnumerateArray());
        Assert.Equal(0, Total(searched));

        var hidden = await h.Get("customer hidden", $"{Products}/{draft}", Customer);
        var missing = await h.Get("customer missing", $"{Products}/9999", Customer);
        Assert.Equal(HttpStatusCode.NotFound, hidden.Status);
        Assert.Equal($"catalogue/Product {draft} was not found.", hidden.Error(HttpStatusCode.NotFound, "notFound"));
        Assert.Equal(hidden.Text.Replace(draft.ToString(), "9999"), missing.Text);

        var visible = await h.Get("customer visible", $"{Products}/{actives[0]}", Customer);
        Assert.Equal(HttpStatusCode.OK, visible.Status);
        Assert.Equal("ACT-1", visible.Body.GetProperty("sku").GetString());

        // A user filter cannot reach what the row filter hides.
        var userFilter = await h.Get("customer user filter", "/api/list/catalogue/ProductList?f=status:eq:Draft", Customer);
        Assert.Equal(0, Total(userFilter));

        // The unfiltered Brand list is untouched.
        Assert.Equal(HttpStatusCode.Created, (await h.Send("brand", HttpMethod.Post, "/api/data/catalogue/Brand", Manager, new { name = "Acme" })).Status);
        Assert.Equal(["Acme"], Values(await h.Get("customer brands", "/api/data/catalogue/Brand", Customer), "name"));
    });

    /// <summary>"Staff sees every product": CatalogueManager and Admin list all three, look them up and read the Draft by id.</summary>
    public static Task StaffSeesEveryProduct(bool postgres) => Run(postgres, async h =>
    {
        var (draft, _) = await Seed(h);
        foreach (var user in new[] { Manager, Admin })
        {
            foreach (var path in new[] { Products, "/api/list/catalogue/ProductList", "/api/query/catalogue/AllProducts" })
            {
                var reply = await h.Get($"{user} {path}", path + "?sort=sku", user);
                Assert.Equal(["ACT-1", "ACT-2", "DRAFT-1"], Values(reply, "sku"));
                Assert.Equal(3, Total(reply));
            }
            Assert.Equal(3, Total(await h.Get($"{user} lookup", "/api/lookup/catalogue/Product", user)));
            Assert.Equal(HttpStatusCode.OK, (await h.Get($"{user} draft by id", $"{Products}/{draft}", user)).Status);
        }
    });

    private static (string Rows, long Audit) Snapshot(RfHarness h) =>
        (string.Join(";", h.Strings("SELECT id, sku, name, status, COALESCE(CAST(deleted_at AS TEXT), '-') FROM catalogue_product ORDER BY id")),
            h.Count("SELECT COUNT(*) FROM karu_audit_entry"));

    /// <summary>Write checks as with a contract: update, delete and a command on a hidden record answer 404 like a missing one
    /// and write nothing; staff can change the same record; a visible record can be changed by Clerk.</summary>
    public static Task HiddenRecordOnUpdateDeleteAndCommand(bool postgres) => Run(postgres, async h =>
    {
        var (draft, actives) = await Seed(h);
        var before = Snapshot(h);
        var put = new { sku = "CHANGED", name = "Changed" };

        var update = await h.Send("clerk update hidden", HttpMethod.Put, $"{Products}/{draft}", Clerk, put);
        var updateMissing = await h.Send("clerk update missing", HttpMethod.Put, $"{Products}/9999", Clerk, put);
        Assert.Equal($"catalogue/Product {draft} was not found.", update.Error(HttpStatusCode.NotFound, "notFound"));
        Assert.Equal(update.Text.Replace(draft.ToString(), "9999"), updateMissing.Text);

        var delete = await h.Send("clerk delete hidden", HttpMethod.Delete, $"{Products}/{draft}", Clerk);
        var deleteMissing = await h.Send("clerk delete missing", HttpMethod.Delete, $"{Products}/9999", Clerk);
        delete.Error(HttpStatusCode.NotFound, "notFound");
        Assert.Equal(delete.Text.Replace(draft.ToString(), "9999"), deleteMissing.Text);

        var command = await h.Send("clerk command hidden", HttpMethod.Post, $"/api/command/catalogue/PublishProduct/{draft}", Clerk);
        var commandMissing = await h.Send("clerk command missing", HttpMethod.Post, "/api/command/catalogue/PublishProduct/9999", Clerk);
        Assert.Equal($"Product {draft} was not found.", command.Error(HttpStatusCode.NotFound, "notFound"));
        Assert.Equal(command.Text.Replace(draft.ToString(), "9999"), commandMissing.Text);
        Assert.Equal(before, Snapshot(h));

        Assert.Equal(HttpStatusCode.OK, (await h.Send("manager update", HttpMethod.Put, $"{Products}/{draft}", Manager, put)).Status);
        Assert.NotEqual(before, Snapshot(h));
        Assert.Equal(HttpStatusCode.OK, (await h.Send("clerk update visible", HttpMethod.Put, $"{Products}/{actives[0]}", Clerk, new { sku = "ACT-1", name = "Renamed" })).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await h.Send("clerk delete visible", HttpMethod.Delete, $"{Products}/{actives[1]}", Clerk)).Status);

        // Permission comes before visibility: Customer may not update, so a hidden record answers 403, not 404.
        var forbidden = await h.Send("customer update", HttpMethod.Put, $"{Products}/{draft}", Customer, put);
        Assert.Equal("Your roles do not allow update on Product.", forbidden.Error(HttpStatusCode.Forbidden, "forbidden"));
    });

    /// <summary>"Same rows": a fixed sequence of filtered reads and refused writes, recorded as status and body text.</summary>
    public static async Task<string> TranscriptOf(bool postgres)
    {
        using var h = RfHarness.Start(postgres, yaml: true);
        var (draft, actives) = await Seed(h);
        foreach (var user in new[] { Customer, Clerk, Manager, Admin })
        {
            await h.Get($"{user} list", Products + "?sort=sku", user);
            await h.Get($"{user} page", "/api/list/catalogue/ProductList?sort=sku&size=2&page=2", user);
            await h.Get($"{user} query", "/api/query/catalogue/AllProducts?sort=sku", user);
            await h.Get($"{user} lookup", "/api/lookup/catalogue/Product", user);
            await h.Get($"{user} lookup q", "/api/lookup/catalogue/Product?q=ACT", user);
            await h.Get($"{user} draft by id", $"{Products}/{draft}", user);
            await h.Get($"{user} active by id", $"{Products}/{actives[0]}", user);
        }
        await h.Send("clerk update hidden", HttpMethod.Put, $"{Products}/{draft}", Clerk, new { sku = "Z", name = "Z" });
        await h.Send("clerk command hidden", HttpMethod.Post, $"/api/command/catalogue/PublishProduct/{draft}", Clerk);
        var text = new StringBuilder();
        foreach (var line in h.Transcript) text.AppendLine(line);
        return text.ToString();
    }
}

public sealed class RowFilterYamlApiTests
{
    [Fact] public Task Customer_sees_active_products_only() => RowFilterYamlApiCases.CustomerSeesActiveProductsOnly(false);
    [Fact] public Task Staff_sees_every_product() => RowFilterYamlApiCases.StaffSeesEveryProduct(false);
    [Fact] public Task Hidden_record_on_update_delete_and_command() => RowFilterYamlApiCases.HiddenRecordOnUpdateDeleteAndCommand(false);
}

/// <summary>The same cases on PostgreSQL, and the transcript compared with SQLite's.</summary>
public sealed class PostgresRowFilterYamlApiTests
{
    [PostgresFact] public Task Customer_sees_active_products_only() => RowFilterYamlApiCases.CustomerSeesActiveProductsOnly(true);
    [PostgresFact] public Task Staff_sees_every_product() => RowFilterYamlApiCases.StaffSeesEveryProduct(true);
    [PostgresFact] public Task Hidden_record_on_update_delete_and_command() => RowFilterYamlApiCases.HiddenRecordOnUpdateDeleteAndCommand(true);

    [PostgresFact]
    public async Task Same_rows_as_sqlite()
    {
        var sqlite = await RowFilterYamlApiCases.TranscriptOf(false);
        var postgres = await RowFilterYamlApiCases.TranscriptOf(true);
        Assert.Contains("200", postgres);
        Assert.Contains("404", postgres);
        Assert.Equal(sqlite, postgres);
    }
}
