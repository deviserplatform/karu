namespace Karu.Runtime.Tests;

/// <summary>
/// add-conditions-audit-row-filter group 12.2 on the real sample (extension project built, SQLite and PostgreSQL):
/// row-filters "Sales list and total", "Sales lookup", "Hidden record by id", "View cannot widen", "Permission before
/// visibility" and "Platform completion is not filtered". <c>ProductsForRole</c> hides Draft products from callers without
/// the Manager role.
/// </summary>
internal static class SampleRowFilterCases
{
    private static readonly string[] Drafts = ["DRF-1", "DRF-2"];
    private static readonly string[] Actives = ["ACT-1", "ACT-2", "ACT-3"];

    /// <summary>Two Draft and three Active products created by the manager; returns the id of DRF-1.</summary>
    private static async Task<(long Draft, (long Brand, long Category) Refs)> Seed(HttpClient manager)
    {
        var refs = await SampleApi.Refs(manager);
        var draft = 0L;
        foreach (var sku in Drafts)
        {
            var id = await SampleApi.CreateProduct(manager, refs, sku, "Draft " + sku);
            if (sku == Drafts[0]) draft = id;
        }
        foreach (var sku in Actives) await SampleApi.CreateProduct(manager, refs, sku, "Active " + sku, active: true);
        return (draft, refs);
    }

    public static Task Reads(bool postgres) => SampleApi.Run(postgres, async h =>
    {
        var manager = await h.Client(TestSupport.Manager);
        var (draft, _) = await Seed(manager);
        string[] everything = [.. Actives, .. Drafts];

        // "Sales list and total": the entity list, the list page and the named query, each with the three Active products
        foreach (var user in new[] { "sales.dev", "warehouse.dev", "support.dev" })
        {
            var client = await h.Client(user);
            foreach (var path in new[] { SampleApi.Products, "/api/list/catalogue/ProductList", "/api/query/catalogue/AllProducts" })
            {
                var list = await SampleApi.Send(client, "GET", path + "?size=50");
                Assert.True(list.Status == 200, $"{user} {path}: {list.Status} {list.Body}");
                Assert.Equal(3, list.Total);
                Assert.Equal(Actives, list.Skus.Order(StringComparer.Ordinal));
            }
            // "Sales lookup": only the Active products are offered
            var lookup = await SampleApi.Send(client, "GET", "/api/lookup/catalogue/Product?size=50");
            Assert.Equal(200, lookup.Status);
            Assert.Equal(3, lookup.Total);
            Assert.DoesNotContain(lookup.Json.GetProperty("items").EnumerateArray(), i => i.GetProperty("display").GetString()!.Contains("Draft"));
            // a name search that would match the drafts finds none of them
            Assert.Equal(0, (await SampleApi.Send(client, "GET", "/api/lookup/catalogue/Product?q=Draft")).Total);
            // "Hidden record by id": 404 as for a missing record
            Assert.Equal(404, (await SampleApi.Send(client, "GET", $"{SampleApi.Products}/{draft}")).Status);
            var missing = await SampleApi.Send(client, "GET", $"{SampleApi.Products}/9999");
            Assert.Equal(404, missing.Status);
            Assert.Equal(missing.Body.Replace("9999", draft.ToString()), (await SampleApi.Send(client, "GET", $"{SampleApi.Products}/{draft}")).Body);
            // "View cannot widen": the Draft view of a caller who may not see drafts is empty, not 403
            var view = await SampleApi.Send(client, "GET", "/api/list/catalogue/ProductList?view=DraftProducts");
            Assert.Equal(200, view.Status);
            Assert.Equal(0, view.Total);
            Assert.Empty(view.Skus);
            // a user filter on status cannot widen it either
            Assert.Equal(0, (await SampleApi.Send(client, "GET", "/api/list/catalogue/ProductList?f=status:eq:Draft")).Total);
        }

        // Manager and Admin (who also has the Manager role) see everything
        foreach (var user in new[] { TestSupport.Manager, "admin.dev" })
        {
            var client = await h.Client(user);
            foreach (var path in new[] { SampleApi.Products, "/api/list/catalogue/ProductList", "/api/query/catalogue/AllProducts" })
            {
                var list = await SampleApi.Send(client, "GET", path + "?size=50");
                Assert.Equal(5, list.Total);
                Assert.Equal(everything.Order(StringComparer.Ordinal), list.Skus.Order(StringComparer.Ordinal));
            }
            Assert.Equal(5, (await SampleApi.Send(client, "GET", "/api/lookup/catalogue/Product?size=50")).Total);
            Assert.Equal(200, (await SampleApi.Send(client, "GET", $"{SampleApi.Products}/{draft}")).Status);
            var view = await SampleApi.Send(client, "GET", "/api/list/catalogue/ProductList?view=DraftProducts");
            Assert.Equal(2, view.Total);
            Assert.Equal(Drafts, view.Skus.Order(StringComparer.Ordinal));
        }

        // other entities carry no row filter
        Assert.Equal(1, (await SampleApi.Send(await h.Client("sales.dev"), "GET", "/api/data/catalogue/Brand")).Total);
    });

    public static Task Writes(bool postgres) => SampleApi.Run(postgres, async h =>
    {
        var manager = await h.Client(TestSupport.Manager);
        var (draft, refs) = await Seed(manager);
        var sales = await h.Client("sales.dev");
        var entries = h.Count("SELECT count(*) FROM karu_audit_entry");

        // "Permission before visibility": Sales may not update products, so a Draft product answers 403, not 404
        var put = await SampleApi.Send(sales, "PUT", $"{SampleApi.Products}/{draft}", SampleApi.Product(refs, "DRF-1", "Renamed"));
        Assert.Equal(403, put.Status);
        Assert.Equal(403, (await SampleApi.Send(sales, "DELETE", $"{SampleApi.Products}/{draft}")).Status);
        Assert.Equal(403, (await SampleApi.Send(sales, "POST", $"/api/command/catalogue/DiscontinueProduct/{draft}")).Status);
        Assert.Equal(entries, h.Count("SELECT count(*) FROM karu_audit_entry"));

        // "Platform completion is not filtered" for the approver, and the published product becomes visible to Sales
        Assert.Equal(3, (await SampleApi.Send(sales, "GET", SampleApi.Products)).Total);
        await TestSupport.Decide(manager, draft, "Approved", "Ready");
        var after = await SampleApi.Send(sales, "GET", SampleApi.Products + "?size=50");
        Assert.Equal(4, after.Total);
        Assert.Contains("DRF-1", after.Skus);
        Assert.Equal(200, (await SampleApi.Send(sales, "GET", $"{SampleApi.Products}/{draft}")).Status);
    });
}

public sealed class SampleRowFilterApiTests
{
    [Fact] public Task Sales_reads_no_draft_products() => SampleRowFilterCases.Reads(false);
    [Fact] public Task Writes_and_completions() => SampleRowFilterCases.Writes(false);
}

public sealed class PostgresSampleRowFilterApiTests
{
    [PostgresFact] public Task Sales_reads_no_draft_products() => SampleRowFilterCases.Reads(true);
    [PostgresFact] public Task Writes_and_completions() => SampleRowFilterCases.Writes(true);
}
