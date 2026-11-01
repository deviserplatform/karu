using System.Net;
using System.Text.Json;

namespace Karu.Runtime.Tests;

/// <summary><c>_actions</c> per record and row, and the metadata per caller (task 12.3; spec commands "Per-record
/// actions", "Same command results on every provider"; ui-metadata "Metadata for the signed-in user"; design D8, D10)
/// on fixtures/catalogue-commands.</summary>
public class RecordActionsApiTests(CommandsRuntimeFactory factory) : IClassFixture<CommandsRuntimeFactory>
{
    private readonly CommandsApi _api = CommandsApi.For(factory);

    private static JsonElement Row(Reply list, long id) =>
        Assert.Single(list.Body.GetProperty("items").EnumerateArray(), i => i.GetProperty("id").GetInt64() == id);

    [Fact]
    public async Task Draft_product_for_a_manager()
    {
        var id = await _api.NewProduct(await _api.NewRefs());
        var r = await _api.Product(id, CommandsApi.Manager);
        Assert.Equal("""["update","PublishProduct"]""", r.Actions);
        Assert.Equal("_actions", r.Body.EnumerateObject().Last().Name);
    }

    [Fact]
    public async Task Read_only_product_for_an_admin()
    {
        var refs = await _api.NewRefs();
        var draft = await _api.NewProduct(refs);
        var active = await _api.NewProduct(refs, "Active");
        var discontinued = await _api.NewProduct(refs, "Discontinued");

        var list = await _api.Get("/api/list/catalogue/ProductList?size=100", CommandsApi.Admin);
        Assert.Equal(HttpStatusCode.OK, list.Status);
        Assert.Equal("""["delete"]""", Row(list, discontinued).GetProperty("_actions").GetRawText());
        // Admin, Manager: delete only when not Active (DeleteProduct availableWhen), update unless Discontinued.
        Assert.Equal("""["update","delete","PublishProduct"]""", Row(list, draft).GetProperty("_actions").GetRawText());
        Assert.Equal("""["update","DiscontinueProduct"]""", Row(list, active).GetProperty("_actions").GetRawText());
        foreach (var item in list.Body.GetProperty("items").EnumerateArray())
            Assert.Equal("_actions", item.EnumerateObject().Last().Name);

        // The same on the data list and by id.
        var data = await _api.Get("/api/data/catalogue/Product?size=100", CommandsApi.Admin);
        Assert.Equal("""["delete"]""", Row(data, discontinued).GetProperty("_actions").GetRawText());
        Assert.Equal("""["delete"]""", (await _api.Product(discontinued, CommandsApi.Admin)).Actions);
    }

    [Fact]
    public async Task Read_only_caller()
    {
        var refs = await _api.NewRefs();
        await _api.NewProduct(refs);
        await _api.NewProduct(refs, "Active");
        await _api.NewProduct(refs, "Discontinued");
        foreach (var path in new[] { "/api/data/catalogue/Product?size=100", "/api/list/catalogue/ProductList?size=100" })
        {
            var list = await _api.Get(path, CommandsApi.Warehouse);
            Assert.Equal(HttpStatusCode.OK, list.Status);
            Assert.NotEmpty(list.Body.GetProperty("items").EnumerateArray());
            Assert.All(list.Body.GetProperty("items").EnumerateArray(), i => Assert.Equal("[]", i.GetProperty("_actions").GetRawText()));
        }
    }

    [Fact]
    public async Task Query_and_lookup_items_have_no_actions()
    {
        await _api.NewProduct(await _api.NewRefs());
        var query = await _api.Get("/api/query/catalogue/AllProducts?size=100", CommandsApi.Manager);
        Assert.All(query.Body.GetProperty("items").EnumerateArray(), i => Assert.False(i.TryGetProperty("_actions", out _)));
        var lookup = await _api.Get("/api/lookup/catalogue/Product", CommandsApi.Manager);
        Assert.All(lookup.Body.GetProperty("items").EnumerateArray(),
            i => Assert.Equal(["id", "display"], i.EnumerateObject().Select(p => p.Name)));
    }

    /// <summary>Spec commands "Condition on a nullable text field" over HTTP on SQLite (see PostgresCommandApiTests).</summary>
    [Fact]
    public async Task Condition_on_a_nullable_text_field()
    {
        var refs = await _api.NewRefs();
        var ok = await _api.NewProduct(refs, note: "OK-1");
        var nonAscii = await _api.NewProduct(refs, note: "Øk");
        var none = await _api.NewProduct(refs);
        var list = await _api.Get("/api/data/catalogue/Product?size=100", CommandsApi.Support);
        Assert.Equal("""["CheckNote"]""", Row(list, ok).GetProperty("_actions").GetRawText());
        Assert.Equal("[]", Row(list, nonAscii).GetProperty("_actions").GetRawText());
        Assert.Equal("[]", Row(list, none).GetProperty("_actions").GetRawText());
        // The refusal uses the same condition.
        Assert.Equal(HttpStatusCode.OK, (await _api.Command("CheckNote", ok, CommandsApi.Support)).Status);
        (await _api.Command("CheckNote", nonAscii, CommandsApi.Support)).Error(HttpStatusCode.Conflict, "notAvailable");
        (await _api.Command("CheckNote", none, CommandsApi.Support)).Error(HttpStatusCode.Conflict, "notAvailable");
    }

    [Fact]
    public async Task Warehouse_metadata()
    {
        var r = await _api.Get("/api/metadata", CommandsApi.Warehouse);
        Assert.Equal(HttpStatusCode.OK, r.Status);
        var pages = r.Body.GetProperty("pages").EnumerateArray().ToList();
        Assert.Equal(["ProductList", "ProductDetail"], pages.Select(p => p.GetProperty("name").GetString()));
        var group = Assert.Single(r.Body.GetProperty("navigation").EnumerateArray());
        Assert.Equal("Catalogue", group.GetProperty("label").GetProperty("text").GetString());
        var item = Assert.Single(group.GetProperty("items").EnumerateArray());
        Assert.Equal(("Products", "ProductList"), (item.GetProperty("label").GetProperty("text").GetString(), item.GetProperty("page").GetString()));
        Assert.False(pages[0].TryGetProperty("actions", out _));
        Assert.Equal(RuntimeFactory.Commit, r.Body.GetProperty("modelCommit").GetString());
        // Warehouse may run nothing on a product: no record actions at all.
        Assert.All(pages, p => Assert.False(p.TryGetProperty("recordActions", out _)));
    }

    [Fact]
    public async Task Manager_metadata_has_the_record_actions_with_hints()
    {
        var r = await _api.Get("/api/metadata", CommandsApi.Manager);
        var detail = r.Body.GetProperty("pages").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "ProductDetail");
        var actions = detail.GetProperty("recordActions").EnumerateArray().ToList();
        Assert.Equal(["update", "PublishProduct", "DiscontinueProduct"], actions.Select(a => a.GetProperty("name").GetString()));
        Assert.Equal("primary", actions[1].GetProperty("intent").GetString());
        Assert.Equal(("danger", true), (actions[2].GetProperty("intent").GetString(), actions[2].GetProperty("confirm").GetBoolean()));
        Assert.Equal("reason", Assert.Single(actions[2].GetProperty("input").EnumerateArray()).GetProperty("field").GetString());
        Assert.Contains(r.Body.GetProperty("pages").EnumerateArray(), p => p.GetProperty("name").GetString() == "ProductCreate");

        var admin = await _api.Get("/api/metadata", CommandsApi.Admin);
        var adminDetail = admin.Body.GetProperty("pages").EnumerateArray().Single(p => p.GetProperty("name").GetString() == "ProductDetail");
        var delete = adminDetail.GetProperty("recordActions").EnumerateArray().Single(a => a.GetProperty("name").GetString() == "delete");
        // The DeleteProduct hint applies to the standard delete (design D10).
        Assert.Equal(("danger", true), (delete.GetProperty("intent").GetString(), delete.GetProperty("confirm").GetBoolean()));
    }
}

/// <summary>ui-metadata "Same metadata for the same roles": the cached body per sorted role set (design D10).</summary>
public class MetadataCacheApiTests(CommandsVariantRuntimeFactory factory) : IClassFixture<CommandsVariantRuntimeFactory>
{
    private readonly CommandsApi _api = CommandsApi.For(factory);

    [Fact]
    public async Task Same_metadata_bytes_for_the_same_roles()
    {
        // manager.dev has [Manager, Sales]; salesmanager.dev has [Sales, Manager].
        var a = await _api.Get("/api/metadata", "manager.dev");
        var b = await _api.Get("/api/metadata", "salesmanager.dev");
        Assert.Equal(HttpStatusCode.OK, a.Status);
        Assert.Equal(a.Text, b.Text);
        Assert.Equal(a.Text, (await _api.Get("/api/metadata", "manager.dev")).Text);
        Assert.NotEqual(a.Text, (await _api.Get("/api/metadata", "warehouse.dev")).Text);
        Assert.DoesNotContain("manager.dev", a.Text);
    }

    [Fact]
    public void Cache_key_is_the_sorted_role_set()
    {
        Assert.Equal("Manager,Sales", MetadataCache.KeyOf(new Karu.Metamodel.Caller("x", new HashSet<string> { "Sales", "Manager" })));
        Assert.Equal("", MetadataCache.KeyOf(new Karu.Metamodel.Caller(null, new HashSet<string>())));
        Assert.Equal("*", MetadataCache.KeyOf(Karu.Metamodel.Caller.Unrestricted));
    }
}
