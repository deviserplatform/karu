using System.Globalization;
using System.Net;

namespace Karu.Runtime.Tests;

/// <summary>The command endpoint and the state rules over HTTP (task 12.2, 12.3; spec commands "Run a command",
/// "Command refusals", "State fields change only through commands", "Read-only records"; data-api "Refused command")
/// on fixtures/catalogue-commands.</summary>
public class CommandApiTests(CommandsRuntimeFactory factory) : IClassFixture<CommandsRuntimeFactory>
{
    private readonly CommandsApi _api = CommandsApi.For(factory);

    // --- Run a command ---

    [Fact]
    public async Task Publish_a_product()
    {
        var id = await _api.NewProduct(await _api.NewRefs());
        var r = await _api.Command("PublishProduct", id, CommandsApi.Manager);
        Assert.True(r.Status == HttpStatusCode.OK, r.Text);
        Assert.Equal(RuntimeFactory.Commit, r.Commit);
        Assert.Equal(id, r.Body.GetProperty("id").GetInt64());
        Assert.Equal("Active", r.Body.GetProperty("status").GetString());
        // The full record with _actions last, for the caller (manager.dev: Manager, Sales).
        Assert.Equal("_actions", r.Body.EnumerateObject().Last().Name);
        Assert.Equal("""["update","DiscontinueProduct"]""", r.Actions);

        var read = await _api.Product(id);
        Assert.Equal("Active", read.Body.GetProperty("status").GetString());
        Assert.Equal(read.Text, r.Text);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("  ")]
    public async Task Empty_object_and_blank_body_count_as_no_input(string raw)
    {
        var id = await _api.NewProduct(await _api.NewRefs());
        var r = await _api.Command("PublishProduct", id, CommandsApi.Manager, raw: raw);
        Assert.True(r.Status == HttpStatusCode.OK, r.Text);
        Assert.Equal("Active", r.Body.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Sets_from_input_now_and_user()
    {
        var id = await _api.NewProduct(await _api.NewRefs(), "Active");
        var before = DateTime.UtcNow.AddSeconds(-1);
        var r = await _api.Command("DiscontinueProduct", id, CommandsApi.Manager, new { reason = "Customer called" });
        Assert.True(r.Status == HttpStatusCode.OK, r.Text);
        Assert.Equal("Discontinued", r.Body.GetProperty("status").GetString());
        Assert.Equal("Customer called", r.Body.GetProperty("note").GetString());
        Assert.Equal("manager.dev", r.Body.GetProperty("discontinuedBy").GetString());
        var at = r.Body.GetProperty("discontinuedAt").GetString()!;
        Assert.Matches(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{3}Z$", at);
        var stamp = DateTime.Parse(at, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal);
        Assert.InRange(stamp, before, DateTime.UtcNow.AddSeconds(1));
        // Read-only now (readonlyWhen), manager.dev may not delete, and no command starts at Discontinued for it.
        Assert.Equal("[]", r.Actions);
        Assert.Equal(r.Text, (await _api.Product(id)).Text);
    }

    [Fact]
    public async Task Unknown_command_or_record()
    {
        var unknown = await _api.Command("PublishProdct", 7, CommandsApi.Manager);
        Assert.Equal("Unknown command 'catalogue/PublishProdct'.", unknown.Error(HttpStatusCode.NotFound, "notFound"));
        Assert.Equal(RuntimeFactory.Commit, unknown.Commit);

        var missing = await _api.Command("PublishProduct", 999999, CommandsApi.Manager);
        Assert.Equal("Product 999999 was not found.", missing.Error(HttpStatusCode.NotFound, "notFound"));

        var notAnId = await _api.Command("PublishProduct", 0, CommandsApi.Manager);
        notAnId.Error(HttpStatusCode.NotFound, "notFound");

        var feature = await _api.Send(HttpMethod.Post, "/api/command/orders/PublishProduct/1", CommandsApi.Manager);
        feature.Error(HttpStatusCode.NotFound, "notFound");
    }

    [Fact]
    public async Task Deleted_record_is_404()
    {
        var id = await _api.NewProduct(await _api.NewRefs());
        Assert.Equal(HttpStatusCode.NoContent, (await _api.Delete("Product", id, CommandsApi.Admin)).Status);
        var r = await _api.Command("PublishProduct", id, CommandsApi.Manager);
        Assert.Equal($"Product {id} was not found.", r.Error(HttpStatusCode.NotFound, "notFound"));
    }

    [Fact]
    public async Task Kind_command_does_not_run_on_the_command_endpoint()
    {
        var id = await _api.NewProduct(await _api.NewRefs());
        var r = await _api.Command("DeleteProduct", id, CommandsApi.Admin);
        Assert.Contains("DeleteProduct", r.Error(HttpStatusCode.NotFound, "notFound"));
        Assert.Equal(HttpStatusCode.OK, (await _api.Product(id)).Status);
    }

    // --- Command refusals ---

    /// <summary>Spec commands "Wrong state" and data-api "Refused command" (error shape).</summary>
    [Fact]
    public async Task Wrong_state_is_a_refused_command()
    {
        var id = await _api.NewProduct(await _api.NewRefs(), "Active");
        var before = (await _api.Product(id)).Text;
        var r = await _api.Command("PublishProduct", id, CommandsApi.Manager);
        Assert.Equal(RuntimeFactory.Commit, r.Commit);
        Assert.Equal($"Publish product is not available for Product {id} in state Active.", r.Error(HttpStatusCode.Conflict, "notAvailable"));
        Assert.Equal(["field", "code", "message"], r.SingleError().EnumerateObject().Select(p => p.Name));
        Assert.Equal(before, (await _api.Product(id)).Text);
    }

    [Fact]
    public async Task Missing_input()
    {
        var id = await _api.NewProduct(await _api.NewRefs(), "Active");
        var before = (await _api.Product(id)).Text;
        var r = await _api.Command("DiscontinueProduct", id, CommandsApi.Manager, raw: "{}");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.Status);
        Assert.Equal(RuntimeFactory.Commit, r.Commit);
        var e = r.SingleError();
        Assert.Equal("reason", e.GetProperty("field").GetString());
        Assert.Equal("required", e.GetProperty("code").GetString());
        Assert.Equal(before, (await _api.Product(id)).Text);
    }

    [Fact]
    public async Task Unknown_input_key_and_too_long_input_are_422()
    {
        var id = await _api.NewProduct(await _api.NewRefs(), "Active");
        var unknown = await _api.Command("DiscontinueProduct", id, CommandsApi.Manager, new { reason = "x", colour = "red" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, unknown.Status);
        var e = unknown.SingleError();
        Assert.Equal(("colour", "unknownField"), (e.GetProperty("field").GetString(), e.GetProperty("code").GetString()));

        var tooLong = await _api.Command("DiscontinueProduct", id, CommandsApi.Manager, new { reason = new string('x', 201) });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, tooLong.Status);
        Assert.Equal("maxLength", tooLong.SingleError().GetProperty("code").GetString());

        var noInput = await _api.Command("PublishProduct", id, CommandsApi.Manager, raw: "[]");
        Assert.NotEqual(HttpStatusCode.OK, noInput.Status);
        Assert.Equal("Active", (await _api.Product(id)).Body.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Malformed_json_body_is_400()
    {
        var id = await _api.NewProduct(await _api.NewRefs());
        var r = await _api.Command("PublishProduct", id, CommandsApi.Manager, raw: "{\"reason\":");
        Assert.Equal(RuntimeFactory.Commit, r.Commit);
        r.Error(HttpStatusCode.BadRequest, "malformedJson");
        Assert.Equal("Draft", (await _api.Product(id)).Body.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Condition_false()
    {
        var id = await _api.NewProduct(await _api.NewRefs(), "Active");
        var r = await _api.Command("ArchiveProduct", id, CommandsApi.Support);
        Assert.Equal($"Archive product is not available for Product {id} in state Active.", r.Error(HttpStatusCode.Conflict, "notAvailable"));

        var discontinued = await _api.NewProduct(await _api.NewRefs(), "Discontinued");
        var ok = await _api.Command("ArchiveProduct", discontinued, CommandsApi.Support);
        Assert.True(ok.Status == HttpStatusCode.OK, ok.Text);
        Assert.Equal("""["ArchiveProduct"]""", ok.Actions);
    }

    // --- State fields change only through commands ---

    [Fact]
    public async Task New_product_starts_as_Draft()
    {
        var refs = await _api.NewRefs();
        var r = await _api.Send(HttpMethod.Post, "/api/data/catalogue/Product", CommandsApi.Manager, CommandsApi.ProductBody(refs));
        Assert.Equal(HttpStatusCode.Created, r.Status);
        Assert.Equal("Draft", r.Body.GetProperty("status").GetString());
        Assert.Equal("""["update","PublishProduct"]""", r.Actions);
    }

    [Fact]
    public async Task Status_in_a_create_body()
    {
        var refs = await _api.NewRefs();
        var body = CommandsApi.ProductBody(refs);
        body["status"] = "Active";
        var r = await _api.Send(HttpMethod.Post, "/api/data/catalogue/Product", CommandsApi.Manager, body);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.Status);
        var e = r.SingleError();
        Assert.Equal(("status", "readOnly"), (e.GetProperty("field").GetString(), e.GetProperty("code").GetString()));
        Assert.Equal("Status changes only through commands.", e.GetProperty("message").GetString());
        var list = await _api.Get("/api/data/catalogue/Product?size=100", CommandsApi.Manager);
        Assert.DoesNotContain(list.Body.GetProperty("items").EnumerateArray(), i => i.GetProperty("sku").GetString() == (string)body["sku"]!);
    }

    [Fact]
    public async Task Update_keeps_the_state()
    {
        var refs = await _api.NewRefs();
        var id = await _api.NewProduct(refs, "Active");
        var sku = (await _api.Product(id)).Body.GetProperty("sku").GetString();
        var r = await _api.Send(HttpMethod.Put, $"/api/data/catalogue/Product/{id}", CommandsApi.Manager,
            CommandsApi.ProductBody(refs, sku, price: "1199.00"));
        Assert.True(r.Status == HttpStatusCode.OK, r.Text);
        Assert.Equal("Active", r.Body.GetProperty("status").GetString());
        Assert.Equal("1199.00", r.Body.GetProperty("price").GetString());
        Assert.Equal("""["update","DiscontinueProduct"]""", r.Actions);
    }

    // --- Read-only records ---

    [Fact]
    public async Task Discontinued_product()
    {
        var refs = await _api.NewRefs();
        var id = await _api.NewProduct(refs, "Discontinued");
        var before = await _api.Product(id);
        var sku = before.Body.GetProperty("sku").GetString();
        var r = await _api.Send(HttpMethod.Put, $"/api/data/catalogue/Product/{id}", CommandsApi.Manager,
            CommandsApi.ProductBody(refs, sku, price: "1.00"));
        Assert.Equal(RuntimeFactory.Commit, r.Commit);
        Assert.Equal($"Update is not available for Product {id}.", r.Error(HttpStatusCode.Conflict, "notAvailable"));
        Assert.Equal(before.Text, (await _api.Product(id)).Text);
    }

    // --- Same results on every provider (the scenario is in CommandApiCases) ---

    [Fact]
    public Task The_command_scenario_gives_the_expected_results() => CommandApiCases.GivesTheExpectedResults(false);

    [Fact]
    public Task Access_checks_come_before_the_lookup() => CommandApiCases.AccessChecksComeBeforeTheLookup(false);
}
