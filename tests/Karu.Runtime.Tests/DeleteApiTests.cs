using System.Net;

namespace Karu.Runtime.Tests;

/// <summary><c>DELETE /api/data/{feature}/{Entity}/{id}</c> (task 12.2; spec data-api "Delete a record", "Referenced
/// records cannot be deleted") on fixtures/catalogue-commands, as admin.dev (Admin, Manager).</summary>
public class DeleteApiTests(CommandsRuntimeFactory factory) : IClassFixture<CommandsRuntimeFactory>
{
    private readonly CommandsApi _api = CommandsApi.For(factory);
    private const string Admin = CommandsApi.Admin;

    [Fact]
    public async Task Delete_a_product()
    {
        var id = await _api.NewProduct(await _api.NewRefs());
        var r = await _api.Delete("Product", id, Admin);
        Assert.Equal(HttpStatusCode.NoContent, r.Status);
        Assert.Equal("", r.Text);
        Assert.Equal(RuntimeFactory.Commit, r.Commit);
        var read = await _api.Product(id, Admin);
        Assert.Equal($"catalogue/Product {id} was not found.", read.Error(HttpStatusCode.NotFound, "notFound"));
        var list = await _api.Get("/api/data/catalogue/Product?size=100", Admin);
        Assert.DoesNotContain(list.Body.GetProperty("items").EnumerateArray(), i => i.GetProperty("id").GetInt64() == id);
    }

    [Fact]
    public async Task Delete_twice()
    {
        var id = await _api.NewProduct(await _api.NewRefs());
        Assert.Equal(HttpStatusCode.NoContent, (await _api.Delete("Product", id, Admin)).Status);
        var again = await _api.Delete("Product", id, Admin);
        Assert.Equal($"catalogue/Product {id} was not found.", again.Error(HttpStatusCode.NotFound, "notFound"));
        Assert.Equal(RuntimeFactory.Commit, again.Commit);
    }

    [Fact]
    public async Task Missing_and_malformed_ids_and_unknown_entities_are_404()
    {
        (await _api.Delete("Product", 999999, Admin)).Error(HttpStatusCode.NotFound, "notFound");
        (await _api.Send(HttpMethod.Delete, "/api/data/catalogue/Product/abc", Admin)).Error(HttpStatusCode.NotFound, "notFound");
        var unknown = await _api.Send(HttpMethod.Delete, "/api/data/catalogue/Prodct/1", Admin);
        Assert.Equal("Unknown entity 'catalogue/Prodct'.", unknown.Error(HttpStatusCode.NotFound, "notFound"));
    }

    /// <summary>The kind: delete command DeleteProduct has <c>availableWhen: { field: status, op: ne, value: Active }</c>.</summary>
    [Fact]
    public async Task Delete_refused_by_condition()
    {
        var id = await _api.NewProduct(await _api.NewRefs(), "Active");
        var r = await _api.Delete("Product", id, Admin);
        Assert.Equal($"Delete is not available for Product {id}.", r.Error(HttpStatusCode.Conflict, "notAvailable"));
        Assert.Equal(HttpStatusCode.OK, (await _api.Product(id, Admin)).Status);
    }

    [Fact]
    public async Task Brand_in_use()
    {
        var refs = await _api.NewRefs();
        await _api.NewProduct(refs);
        await _api.NewProduct(refs, "Active");
        var r = await _api.Delete("Brand", refs.Brand, Admin);
        Assert.Equal($"Brand {refs.BrandName} is used by 2 Products.", r.Error(HttpStatusCode.Conflict, "referenced"));
        Assert.Equal(HttpStatusCode.OK, (await _api.Get($"/api/data/catalogue/Brand/{refs.Brand}", Admin)).Status);
    }

    [Fact]
    public async Task References_from_deleted_records_do_not_count()
    {
        var refs = await _api.NewRefs();
        var product = await _api.NewProduct(refs);
        Assert.Equal(HttpStatusCode.NoContent, (await _api.Delete("Product", product, Admin)).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await _api.Delete("Brand", refs.Brand, Admin)).Status);
        (await _api.Get($"/api/data/catalogue/Brand/{refs.Brand}", Admin)).Error(HttpStatusCode.NotFound, "notFound");
    }

    [Fact]
    public async Task Category_used_as_a_parent()
    {
        var audio = CommandsApi.Unique("Audio");
        var parent = await _api.Create("Category", new { name = audio });
        await _api.Create("Category", new { name = CommandsApi.Unique("Headphones"), parent });
        var r = await _api.Delete("Category", parent, Admin);
        Assert.Equal($"Category {audio} is used by 1 Categories.", r.Error(HttpStatusCode.Conflict, "referenced"));
        Assert.Equal(HttpStatusCode.OK, (await _api.Get($"/api/data/catalogue/Category/{parent}", Admin)).Status);
    }

    [Fact]
    public async Task One_referenced_error_per_referencing_entity()
    {
        var refs = await _api.NewRefs();
        await _api.NewProduct(refs);
        await _api.Create("Category", new { name = CommandsApi.Unique("Child"), parent = refs.Category });
        var r = await _api.Delete("Category", refs.Category, Admin);
        Assert.Equal(HttpStatusCode.Conflict, r.Status);
        var errors = r.Body.GetProperty("errors").EnumerateArray().ToList();
        Assert.Equal(2, errors.Count);
        Assert.All(errors, e => Assert.Equal("referenced", e.GetProperty("code").GetString()));
        Assert.EndsWith("is used by 1 Products.", errors[0].GetProperty("message").GetString());
        Assert.EndsWith("is used by 1 Categories.", errors[1].GetProperty("message").GetString());
    }
}
