using System.Net;
using System.Text.RegularExpressions;

namespace Karu.Runtime.Tests;

/// <summary>
/// Task 12.1: the command, delete and <c>_actions</c> scenario over fixtures/catalogue-commands, run on SQLite
/// (<c>false</c>) or PostgreSQL (<c>true</c>) (spec commands "Same command results on every provider"): the lifecycle,
/// refusals, a referenced delete and "Condition on a nullable text field". <c>$now</c> values are compared by shape and
/// read back unchanged on each. The PostgreSQL tests compare both runs.
/// </summary>
internal static class CommandApiCases
{
    internal sealed record Exchange(string Request, int Status, string Body);

    private static readonly Regex Timestamp = new(@"\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{3}Z", RegexOptions.Compiled);

    /// <summary>The same requests on a fresh database; brand and category names are fixed, so ids and bodies match.</summary>
    private static async Task<List<Exchange>> Scenario(CommandsApi api)
    {
        var log = new List<Exchange>();
        async Task<Reply> Do(string label, Func<Task<Reply>> send)
        {
            var r = await send();
            Assert.Equal(RuntimeFactory.Commit, r.Commit);
            log.Add(new(label, (int)r.Status, Timestamp.Replace(r.Text, "<now>")));
            return r;
        }

        var brand = await api.Create("Brand", new { name = "Lumina" });
        var category = await api.Create("Category", new { name = "Televisions" });
        var refs = new CommandsApi.Refs(brand, "Lumina", category);
        Task<long> NewProduct(string sku, string? note) => api.Create("Product", CommandsApi.ProductBody(refs, sku, note: note));

        // Lifecycle: Draft -> Active -> Discontinued, sets from $input, $now and $user.
        var p = await NewProduct("TV-1", null);
        Assert.Equal("Draft", (await Do("read draft", () => api.Product(p))).Body.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.OK, (await Do("publish", () => api.Command("PublishProduct", p, CommandsApi.Manager))).Status);
        var refused = await Do("publish again", () => api.Command("PublishProduct", p, CommandsApi.Manager));
        refused.Error(HttpStatusCode.Conflict, "notAvailable");
        Assert.Contains("in state Active", refused.SingleError().GetProperty("message").GetString());
        await Do("discontinue without reason", () => api.Command("DiscontinueProduct", p, CommandsApi.Manager, raw: "{}"));
        var discontinued = await Do("discontinue", () => api.Command("DiscontinueProduct", p, CommandsApi.Manager, new { reason = "Customer called" }));
        Assert.Equal(HttpStatusCode.OK, discontinued.Status);
        Assert.Equal("Discontinued", discontinued.Body.GetProperty("status").GetString());
        Assert.Equal("manager.dev", discontinued.Body.GetProperty("discontinuedBy").GetString());
        var read = await Do("read discontinued", () => api.Product(p));
        Assert.Equal(discontinued.Text, read.Text); // $now reads back the same value
        await Do("update discontinued", () => api.Send(HttpMethod.Put, $"/api/data/catalogue/Product/{p}", CommandsApi.Manager,
            CommandsApi.ProductBody(refs, "TV-1", price: "1.00")));
        await Do("archive active? no: discontinued", () => api.Command("ArchiveProduct", p, CommandsApi.Support));

        // Delete: refused by condition, referenced, then allowed.
        var active = await NewProduct("TV-2", null);
        await api.Command("PublishProduct", active, CommandsApi.Manager);
        await Do("delete active", () => api.Delete("Product", active, CommandsApi.Admin));
        await Do("delete brand in use", () => api.Delete("Brand", brand, CommandsApi.Admin));
        await Do("delete discontinued", () => api.Delete("Product", p, CommandsApi.Admin));
        await Do("delete brand still in use", () => api.Delete("Brand", brand, CommandsApi.Admin));
        await Do("delete twice", () => api.Delete("Product", p, CommandsApi.Admin));

        // Condition on a nullable text field: OK-1, Øk and null.
        var ok = await NewProduct("N-1", "OK-1");
        var nonAscii = await NewProduct("N-2", "Øk");
        var none = await NewProduct("N-3", null);
        var list = await Do("support list", () => api.Get("/api/data/catalogue/Product?size=100&sort=sku", CommandsApi.Support));
        string Actions(long id) => list.Body.GetProperty("items").EnumerateArray()
            .Single(i => i.GetProperty("id").GetInt64() == id).GetProperty("_actions").GetRawText();
        Assert.Equal("""["CheckNote"]""", Actions(ok));
        Assert.Equal("[]", Actions(nonAscii));
        Assert.Equal("[]", Actions(none));
        await Do("check note ok", () => api.Command("CheckNote", ok, CommandsApi.Support));
        await Do("check note non-ascii", () => api.Command("CheckNote", nonAscii, CommandsApi.Support));
        await Do("check note null", () => api.Command("CheckNote", none, CommandsApi.Support));
        await Do("admin list page", () => api.Get("/api/list/catalogue/ProductList?size=100", CommandsApi.Admin));
        await Do("warehouse list page", () => api.Get("/api/list/catalogue/ProductList?size=100", CommandsApi.Warehouse));
        return log;
    }

    /// <summary>Runs the scenario on a fresh runtime of the chosen database.</summary>
    internal static async Task<List<Exchange>> Run(bool postgres)
    {
        if (postgres)
        {
            using var factory = new PgCommandsRuntimeFactory();
            return await Scenario(CommandsApi.For(factory));
        }
        else
        {
            using var factory = new CommandsRuntimeFactory();
            return await Scenario(CommandsApi.For(factory));
        }
    }

    /// <summary>Runs the scenario on one database and checks what it claims to exercise.</summary>
    internal static async Task GivesTheExpectedResults(bool postgres) => AssertSpotChecks(await Run(postgres));

    internal static void AssertSpotChecks(List<Exchange> log)
    {
        int Status(string request) => log.Single(e => e.Request == request).Status;
        Assert.Equal(409, Status("publish again"));
        Assert.Equal(422, Status("discontinue without reason"));
        Assert.Equal(409, Status("update discontinued"));
        Assert.Equal(200, Status("archive active? no: discontinued"));
        Assert.Equal(409, Status("delete active"));
        Assert.Equal(409, Status("delete brand in use"));
        Assert.Contains("is used by 2 Products.", log.Single(e => e.Request == "delete brand in use").Body);
        Assert.Equal(204, Status("delete discontinued"));
        Assert.Contains("is used by 1 Products.", log.Single(e => e.Request == "delete brand still in use").Body);
        Assert.Equal(404, Status("delete twice"));
        Assert.Equal(200, Status("check note ok"));
        Assert.Equal(409, Status("check note non-ascii"));
        Assert.Equal(409, Status("check note null"));
    }

    /// <summary>Spec access-control: the role check answers before the record is looked up.</summary>
    internal static async Task AccessChecksComeBeforeTheLookup(bool postgres)
    {
        if (postgres)
        {
            using var factory = new PgCommandsRuntimeFactory();
            await Checks(CommandsApi.For(factory));
        }
        else
        {
            using var factory = new CommandsRuntimeFactory();
            await Checks(CommandsApi.For(factory));
        }

        static async Task Checks(CommandsApi api)
        {
            (await api.Command("PublishProduct", 999, CommandsApi.Sales)).Error(HttpStatusCode.Forbidden, "forbidden");
            (await api.Command("PublishProduct", 999, CommandsApi.Manager)).Error(HttpStatusCode.NotFound, "notFound");
            (await api.Delete("Brand", 999, CommandsApi.Manager)).Error(HttpStatusCode.Forbidden, "forbidden");
            (await api.Get("/api/lookup/catalogue/Brand", CommandsApi.Warehouse)).Error(HttpStatusCode.Forbidden, "forbidden");
        }
    }
}
