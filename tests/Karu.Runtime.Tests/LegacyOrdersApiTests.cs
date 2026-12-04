using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Karu.Data.Sqlite;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace Karu.Runtime.Tests;

/// <summary>add-storage-mapping 13.2: <c>samples/legacy-orders</c> over HTTP on SQLite (data-api "Read a read-only employee",
/// "Create a read-only employee", "Delete a customer"; storage-mapping "Flag delete", "Hard delete", "Join to a mapped
/// target"). Each test runs the sample from a temp copy whose database is built from <c>fixtures/sqlite.sql</c> and signs
/// in as the sample's dev user <c>clerk.dev</c> (role Clerk), so the runtime starts in Development.</summary>
public sealed class LegacyOrdersApiTests
{
    private static Func<string, string?> Env => n => n == "KARU_MODEL_COMMIT" ? RuntimeFactory.Commit : null;

    private static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }

    private static string Database(string root) => Path.Combine(root, "data", "legacy-orders.db");

    private static string Scalar(string root, string sql)
    {
        using var c = new SqliteProvider(Database(root)).Connections.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToString(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture)!;
    }

    /// <summary>Runs <paramref name="test"/> against the sample started on a fresh database, with a signed-in client.</summary>
    private static async Task Run(Func<HttpClient, string, Task> test)
    {
        var root = Path.Combine(TestSupport.NewTempDir(), "legacy-orders");
        CopyDir(Path.Combine(TestSupport.RepoRoot, "samples", "legacy-orders"), root);
        Directory.CreateDirectory(Path.Combine(root, "data"));
        var script = File.ReadAllText(Path.Combine(root, "fixtures", "sqlite.sql"));
        using (var c = new SqliteProvider(Database(root)).Connections.Open())
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = script;
            cmd.ExecuteNonQuery();
        }
        await using var app = RuntimeHost.Build(new RuntimeOptions(root), TestSupport.Development("--urls", "http://127.0.0.1:0"), null, Env);
        await app.StartAsync();
        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            using var client = await TestSupport.SignIn(new HttpClient { BaseAddress = new Uri(address) }, "clerk.dev");
            await test(client, root);
        }
        finally
        {
            await app.StopAsync();
        }
    }

    private static async Task<JsonElement> Body(HttpResponseMessage response, HttpStatusCode status)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"{(int)response.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement;
    }

    private static async Task Refused(HttpResponseMessage response, string code, string message)
    {
        var error = (await Body(response, HttpStatusCode.MethodNotAllowed)).GetProperty("errors").EnumerateArray().Single();
        Assert.Equal(code, error.GetProperty("code").GetString());
        Assert.Equal(JsonValueKind.Null, error.GetProperty("field").ValueKind);
        Assert.Equal(message, error.GetProperty("message").GetString());
    }

    [Fact]
    public Task Read_a_read_only_employee() => Run(async (client, _) =>
    {
        var employee = await Body(await client.GetAsync("/api/data/sales/Employee/2"), HttpStatusCode.OK);
        Assert.Equal("Fuller", employee.GetProperty("lastName").GetString());
        Assert.Equal("2018-08-14", employee.GetProperty("hiredOn").GetString());
        var list = await Body(await client.GetAsync("/api/data/sales/Employee"), HttpStatusCode.OK);
        Assert.Equal(3, list.GetProperty("total").GetInt32());
        // A read-only entity offers no write actions.
        Assert.All(list.GetProperty("items").EnumerateArray(), i =>
            Assert.DoesNotContain(i.GetProperty("_actions").EnumerateArray().Select(a => a.GetString()), a => a is "update" or "delete"));
        // The view is listed and read by its key.
        var sales = await Body(await client.GetAsync("/api/data/sales/ProductSales/1"), HttpStatusCode.OK);
        Assert.Equal(5, sales.GetProperty("unitsSold").GetInt32());
    });

    [Fact]
    public Task Create_update_and_delete_a_read_only_employee_return_405_and_write_nothing() => Run(async (client, root) =>
    {
        await Refused(await client.PostAsJsonAsync("/api/data/sales/Employee", new { firstName = "Eve", lastName = "New" }),
            "readOnlyEntity", "Employee is read-only.");
        await Refused(await client.PutAsJsonAsync("/api/data/sales/Employee/2", new { firstName = "Eve", lastName = "New" }),
            "readOnlyEntity", "Employee is read-only.");
        await Refused(await client.DeleteAsync("/api/data/sales/Employee/2"), "readOnlyEntity", "Employee is read-only.");
        await Refused(await client.PostAsJsonAsync("/api/data/sales/ProductSales", new { name = "x", unitsSold = 1 }),
            "readOnlyEntity", "Product sales is read-only.");
        Assert.Equal("3", Scalar(root, "SELECT count(*) FROM employees"));
        Assert.Equal("Fuller", Scalar(root, "SELECT last_name FROM employees WHERE employee_id = 2"));
    });

    [Fact]
    public Task Delete_a_customer() => Run(async (client, root) =>
    {
        await Refused(await client.DeleteAsync("/api/data/sales/Customer/4"), "deleteDisabled", "Customer cannot be deleted.");
        Assert.Equal("4", Scalar(root, "SELECT count(*) FROM Customers"));
        // Create and update stay available.
        var created = await Body(await client.PostAsJsonAsync("/api/data/sales/Customer",
            new { companyName = "Nordlicht", place = new { city = "Kiel", country = "Germany" } }), HttpStatusCode.Created);
        Assert.Equal(5, created.GetProperty("id").GetInt32());
        var updated = await Body(await client.PutAsJsonAsync("/api/data/sales/Customer/5",
            new { companyName = "Nordlicht AG", place = new { city = "Kiel", country = "Germany" } }), HttpStatusCode.OK);
        Assert.Equal("Nordlicht AG", updated.GetProperty("companyName").GetString());
        Assert.Equal("Kiel", Scalar(root, "SELECT City FROM Customers WHERE CustomerID = 5"));
        await Refused(await client.DeleteAsync("/api/data/sales/Category/1"), "deleteDisabled", "Category cannot be deleted.");
    });

    [Fact]
    public Task Flag_delete() => Run(async (client, root) =>
    {
        var created = await Body(await client.PostAsJsonAsync("/api/data/sales/Product",
            new { name = "Tofu", category = 3, unitPrice = "23.25", discontinued = false }), HttpStatusCode.Created);
        var id = created.GetProperty("id").GetInt32();
        Assert.Equal(7, id);
        Assert.Equal("0", Scalar(root, $"SELECT is_deleted FROM products WHERE product_id = {id}"));

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/data/sales/Product/{id}")).StatusCode);
        // The row stays with its flag set and every other column unchanged.
        Assert.Equal("1", Scalar(root, $"SELECT is_deleted FROM products WHERE product_id = {id}"));
        Assert.Equal("Tofu|3|23.25|0", Scalar(root, $"SELECT product_name || '|' || category_id || '|' || unit_price || '|' || discontinued FROM products WHERE product_id = {id}"));

        var list = await Body(await client.GetAsync("/api/data/sales/Product?size=100"), HttpStatusCode.OK);
        Assert.Equal(5, list.GetProperty("total").GetInt32());
        Assert.DoesNotContain(list.GetProperty("items").EnumerateArray(), i => i.GetProperty("id").GetInt32() == id);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/data/sales/Product/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/data/sales/Product/{id}")).StatusCode);

        // A product with live order items is refused, not flagged.
        var referenced = await client.DeleteAsync("/api/data/sales/Product/1");
        var error = (await Body(referenced, HttpStatusCode.Conflict)).GetProperty("errors").EnumerateArray().Single();
        Assert.Equal("referenced", error.GetProperty("code").GetString());
        Assert.Equal("0", Scalar(root, "SELECT is_deleted FROM products WHERE product_id = 1"));
    });

    [Fact]
    public Task Timestamp_delete() => Run(async (client, root) =>
    {
        var created = await Body(await client.PostAsJsonAsync("/api/data/sales/Order",
            new { customer = 1, orderDate = "2024-06-01T10:00:00Z", shipCity = "Berlin" }), HttpStatusCode.Created);
        var id = created.GetProperty("id").GetInt32();
        Assert.Equal(5, id);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/data/sales/Order/{id}")).StatusCode);
        Assert.NotEqual("", Scalar(root, $"SELECT CancelledAt FROM Orders WHERE OrderID = {id}"));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/data/sales/Order/{id}")).StatusCode);
        var list = await Body(await client.GetAsync("/api/data/sales/Order"), HttpStatusCode.OK);
        Assert.Equal(3, list.GetProperty("total").GetInt32());
    });

    [Fact]
    public Task Hard_delete() => Run(async (client, root) =>
    {
        var item = await Body(await client.GetAsync("/api/data/sales/OrderItem/3"), HttpStatusCode.OK);
        Assert.Equal(5, item.GetProperty("quantity").GetInt32());
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync("/api/data/sales/OrderItem/3")).StatusCode);
        Assert.Equal("0", Scalar(root, "SELECT count(*) FROM order_items WHERE order_item_id = 3"));
        Assert.Equal("7", Scalar(root, "SELECT count(*) FROM order_items"));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/data/sales/OrderItem/3")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync("/api/data/sales/OrderItem/3")).StatusCode);
    });

    [Fact]
    public Task Join_to_a_mapped_target() => Run(async (client, _) =>
    {
        // Orders reference Customers.CustomerID and Employees.employee_id; the list shows the targets' display text.
        var list = await Body(await client.GetAsync("/api/data/sales/Order?sort=id"), HttpStatusCode.OK);
        var items = list.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(3, items.Count);
        Assert.Equal(["Alfreds Futterkiste", "Ana Trujillo Emparedados", "Around the Horn"],
            items.Select(i => i.GetProperty("customer").GetProperty("display").GetString()));
        Assert.Equal(["Nancy", "Andrew", "Nancy"], items.Select(i => i.GetProperty("employee").GetProperty("display").GetString()));
        var item = await Body(await client.GetAsync("/api/data/sales/OrderItem/5"), HttpStatusCode.OK);
        Assert.Equal("Gumbo Mix", item.GetProperty("product").GetProperty("display").GetString());
        Assert.Equal(3, item.GetProperty("order").GetProperty("id").GetInt32());

        var lookup = await Body(await client.GetAsync("/api/lookup/sales/Customer?q=Ana"), HttpStatusCode.OK);
        Assert.Equal(2, lookup.GetProperty("items")[0].GetProperty("id").GetInt32());
    });

    [Fact]
    public Task Sorting_a_list_by_a_nullable_text_column() => Run(async (client, _) =>
    {
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/data/sales/Order",
            new { customer = 1, orderDate = "2024-06-02T10:00:00Z" })).StatusCode);
        var asc = await Body(await client.GetAsync("/api/data/sales/Order?sort=shipCity"), HttpStatusCode.OK);
        Assert.Equal(JsonValueKind.Null, asc.GetProperty("items")[0].GetProperty("shipCity").ValueKind);
        var desc = await Body(await client.GetAsync("/api/data/sales/Order?sort=shipCity&dir=desc"), HttpStatusCode.OK);
        Assert.Equal(JsonValueKind.Null, desc.GetProperty("items")[3].GetProperty("shipCity").ValueKind);
        Assert.Equal("Mexico City", desc.GetProperty("items")[0].GetProperty("shipCity").GetString());
    });
}
