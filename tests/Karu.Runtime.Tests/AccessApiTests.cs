using System.Net;

namespace Karu.Runtime.Tests;

/// <summary>Permissions on every endpoint, checked before the record lookup (task 12.1; spec access-control
/// "Permissions enforced on the API", "Deny by default"; design D4, D10) on fixtures/catalogue-commands.</summary>
public class AccessApiTests(CommandsRuntimeFactory factory) : IClassFixture<CommandsRuntimeFactory>
{
    private readonly CommandsApi _api = CommandsApi.For(factory);

    [Fact]
    public async Task Warehouse_may_not_edit()
    {
        var refs = await _api.NewRefs();
        var id = await _api.NewProduct(refs);
        var before = (await _api.Product(id)).Text;

        var r = await _api.Send(HttpMethod.Put, $"/api/data/catalogue/Product/{id}", CommandsApi.Warehouse,
            CommandsApi.ProductBody(refs, price: "1199.00"));
        Assert.Equal("Your roles do not allow update on Product.", r.Error(HttpStatusCode.Forbidden, "forbidden"));
        Assert.Equal(before, (await _api.Product(id)).Text);
    }

    [Fact]
    public async Task Command_role()
    {
        var id = await _api.NewProduct(await _api.NewRefs());
        var r = await _api.Command("PublishProduct", id, CommandsApi.Sales);
        Assert.Equal("Your roles do not allow Publish product on Product.", r.Error(HttpStatusCode.Forbidden, "forbidden"));
        Assert.Equal("Draft", (await _api.Product(id)).Body.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Lookup_needs_read_on_the_target()
    {
        var r = await _api.Get("/api/lookup/catalogue/Brand", CommandsApi.Warehouse);
        Assert.Equal("Your roles do not allow read on Brand.", r.Error(HttpStatusCode.Forbidden, "forbidden"));
        Assert.Equal(HttpStatusCode.OK, (await _api.Get("/api/lookup/catalogue/Brand", CommandsApi.Manager)).Status);
        Assert.Equal(HttpStatusCode.OK, (await _api.Get("/api/lookup/catalogue/Product", CommandsApi.Warehouse)).Status);
    }

    [Theory]
    [InlineData("/api/query/catalogue/AllProducts")]
    [InlineData("/api/list/catalogue/ProductList")]
    [InlineData("/api/data/catalogue/Product")]
    public async Task Query_and_list_page_reads_need_read_on_the_source_entity(string path)
    {
        await _api.NewProduct(await _api.NewRefs());
        var refused = await _api.Get(path, CommandsApi.Finance);
        Assert.Equal("Your roles do not allow read on Product.", refused.Error(HttpStatusCode.Forbidden, "forbidden"));
        Assert.Equal(RuntimeFactory.Commit, refused.Commit);

        var allowed = await _api.Get(path, CommandsApi.Warehouse);
        Assert.Equal(HttpStatusCode.OK, allowed.Status);
        Assert.True(allowed.Body.GetProperty("total").GetInt32() > 0);
    }

    [Fact]
    public async Task Create_needs_create()
    {
        var refs = await _api.NewRefs();
        var r = await _api.Send(HttpMethod.Post, "/api/data/catalogue/Product", CommandsApi.Sales, CommandsApi.ProductBody(refs));
        Assert.Equal("Your roles do not allow create on Product.", r.Error(HttpStatusCode.Forbidden, "forbidden"));
        var brand = await _api.Send(HttpMethod.Post, "/api/data/catalogue/Brand", CommandsApi.Admin, new { name = CommandsApi.Unique("B") });
        Assert.Equal(HttpStatusCode.Created, brand.Status); // admin.dev holds Manager
    }

    /// <summary>Design D4: the permission is checked before the lookup, so ids cannot be probed.</summary>
    [Theory]
    [InlineData("GET", "/api/data/catalogue/Product/999999", "finance.dev", "read")]
    [InlineData("GET", "/api/data/catalogue/Product/abc", "finance.dev", "read")]
    [InlineData("PUT", "/api/data/catalogue/Product/999999", "warehouse.dev", "update")]
    [InlineData("DELETE", "/api/data/catalogue/Product/999999", "manager.dev", "delete")]
    [InlineData("POST", "/api/command/catalogue/PublishProduct/999999", "sales.dev", "Publish product")]
    [InlineData("POST", "/api/command/catalogue/PublishProduct/abc", "sales.dev", "Publish product")]
    public async Task Permission_is_checked_before_the_record_lookup(string method, string path, string user, string action)
    {
        var r = await _api.Send(new HttpMethod(method), path, user, raw: method is "PUT" or "POST" ? "{" : null);
        Assert.Equal($"Your roles do not allow {action} on Product.", r.Error(HttpStatusCode.Forbidden, "forbidden"));
    }

    [Fact]
    public async Task Unknown_elements_are_404_before_the_permission_check()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _api.Get("/api/data/catalogue/Prodct", CommandsApi.Finance)).Status);
        var r = await _api.Command("PublishProdct", 1, CommandsApi.Sales);
        Assert.Contains("PublishProdct", r.Error(HttpStatusCode.NotFound, "notFound"));
    }

    [Fact]
    public async Task Without_a_session_every_new_endpoint_is_401()
    {
        foreach (var (method, path) in new[]
        {
            (HttpMethod.Post, "/api/command/catalogue/PublishProduct/1"),
            (HttpMethod.Delete, "/api/data/catalogue/Product/1"),
            (HttpMethod.Get, "/api/metadata"),
        })
        {
            var r = await _api.Send(method, path, null);
            r.Error(HttpStatusCode.Unauthorized, "unauthenticated");
        }
    }
}

/// <summary>Spec access-control "Missing delete list": on a copy of catalogue-commands whose Brand has no delete list, a
/// caller with every declared role may not delete a brand.</summary>
public class MissingDeleteListTests(CommandsVariantRuntimeFactory factory) : IClassFixture<CommandsVariantRuntimeFactory>
{
    private readonly CommandsApi _api = CommandsApi.For(factory);

    [Fact]
    public async Task Missing_delete_list()
    {
        var brand = await _api.Create("Brand", new { name = CommandsApi.Unique("Unused") });
        var r = await _api.Delete("Brand", brand, "all.dev");
        Assert.Equal("Your roles do not allow delete on Brand.", r.Error(HttpStatusCode.Forbidden, "forbidden"));
        Assert.Equal(HttpStatusCode.OK, (await _api.Get($"/api/data/catalogue/Brand/{brand}", "all.dev")).Status);
        // Nor does it list delete for the brand.
        Assert.Equal("""["update"]""", (await _api.Get($"/api/data/catalogue/Brand/{brand}", "all.dev")).Actions);
    }
}
