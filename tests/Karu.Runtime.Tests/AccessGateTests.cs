using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Karu.Data.Commands;
using Karu.Data.Records;
using Karu.Data.Sqlite;
using Karu.Metamodel;
using Karu.Metamodel.Infra;
using Karu.Metamodel.Ui;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Karu.Runtime.Tests;

public class AccessGateTests
{
    private static AppModel Model(bool roles) => new("test", "Test", [], new DataSourceDef("default", "sqlite", "unused.db"))
        { Roles = roles ? ["Admin"] : [] };

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Authenticated_caller_keeps_exact_initiating_identity_and_roles_when_ordinary_checks_are_off(bool accessChecks)
    {
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([
                new Claim(ClaimTypes.Name, "Exact.Actor"),
                new Claim(ClaimTypes.Role, "Admin"),
                new Claim(ClaimTypes.Role, "System"),
            ], "test-authentication")),
        };
        var model = Model(accessChecks);
        var caller = context.GetCaller(model);
        Assert.Equal("Exact.Actor", caller.Name);
        Assert.True(caller.Roles.SetEquals(["Admin", "System"]));
        Assert.False(caller.IsUnrestricted);
        var entity = new EntityDef("tests", "Item", []);
        Assert.Equal(!accessChecks, Access.Allows(model, entity, StandardAction.Create, caller));
        var system = new CommandDef("Finish", "tests", "Tests.Item", CommandKind.Custom, null, null, [],
            [new SetDef("actor", SetToken.User)], []) { SystemOnly = true };
        Assert.False(Access.Allows(model, system, caller));
    }

    [Fact]
    public async Task Authenticated_no_role_HTTP_write_persists_the_real_user_without_acquiring_System_authority()
    {
        // Code-built identity isolates the request boundary from YAML's nonempty dev-user role restriction.
        // Neither authentication nor System-looking claims may require enabling ordinary role checks.
        var folder = TestSupport.NewTempDir();
        var provider = new SqliteProvider(Path.Combine(folder, "identity.db"));
        provider.RegisterTypeHandlers();
        using (var connection = provider.Connections.Open())
        using (var ddl = connection.CreateCommand())
        {
            ddl.CommandText = "CREATE TABLE tests_item (id INTEGER PRIMARY KEY AUTOINCREMENT, actor TEXT, deleted_at TEXT)";
            ddl.ExecuteNonQuery();
        }
        var entity = new EntityDef("tests", "Item", [new FieldDef("actor", FieldType.String, "actor", new Label("actor", "Actor"))]);
        var stamp = new CommandDef("Stamp", "tests", "Tests.Item", CommandKind.Custom, null, null, [],
            [new SetDef("actor", SetToken.User)], []);
        var system = new CommandDef("Finish", "tests", "Tests.Item", CommandKind.Custom, null, null, [],
            [new SetDef("actor", SetToken.User)], []) { SystemOnly = true };
        var model = new AppModel("test", "Test", [new FeatureDef("tests", "Tests", [entity]) { Commands = [stamp, system] }],
            new DataSourceDef("default", "sqlite", "unused.db"));
        Assert.False(model.AccessChecks);
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddDevIdentity(new IdentityDef([new DevUserDef("Exact.Actor", []), new DevUserDef("System", ["System", "Admin"])]));
        builder.Services.AddSingleton(new RecordService(provider, model));
        builder.Services.AddSingleton(new CommandService(provider, model));
        builder.Services.AddSingleton(new RecordActions(provider, model));
        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAccessGate(model);
        ApiEndpoints.Map(app, model, UiOverrides.Empty, new MetadataCache(model, UiOverrides.Empty, "test"));
        await app.StartAsync();
        using var client = app.GetTestClient();
        client.DefaultRequestHeaders.Add("Cookie", $"{DevIdentity.CookieName}=Exact.Actor");
        using var created = await client.PostAsJsonAsync("/api/data/tests/Item", new { });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var createdJson = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        var id = createdJson.RootElement.GetProperty("id").GetInt64();
        using var response = await client.PostAsync($"/api/command/tests/Stamp/{id}", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Exact.Actor", json.RootElement.GetProperty("actor").GetString());
        var before = await client.GetStringAsync($"/api/data/tests/Item/{id}");
        client.DefaultRequestHeaders.Remove("Cookie");
        client.DefaultRequestHeaders.Add("Cookie", $"{DevIdentity.CookieName}=System");
        using var refused = await client.PostAsync($"/api/command/tests/Finish/{id}", null);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal(before, await client.GetStringAsync($"/api/data/tests/Item/{id}"));
        await app.StopAsync();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Unauthenticated_name_role_and_header_claims_never_become_an_initiating_identity(bool accessChecks)
    {
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([
                new Claim(ClaimTypes.Name, "System"), new Claim(ClaimTypes.Role, "System"),
            ])), // no authentication type: not signed in
        };
        context.Request.Headers["X-User"] = "System";
        context.Request.Headers["X-Roles"] = "System";
        var caller = context.GetCaller(Model(accessChecks));
        Assert.Null(caller.Name);
        Assert.Empty(caller.Roles);
        Assert.Equal(!accessChecks, caller.IsUnrestricted);
    }
}
