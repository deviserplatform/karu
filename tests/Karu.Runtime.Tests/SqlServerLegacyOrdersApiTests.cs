using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Karu.Data.SqlServer;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

namespace Karu.Runtime.Tests;

/// <summary>
/// A temp copy of <c>samples/legacy-orders</c> over a SQL Server login that holds <c>fixtures/sqlserver.sql</c>
/// (add-sqlserver-existing-databases 7.4). The copy has a <c>sql</c> data source reading a per-test variable, with a platform schema
/// of its own (dropped with the login), and, unless <c>storageForm</c> is false, the SQL Server form of its storage file (design D2).
/// The four literals are copied from <c>SqlServerSampleStorage</c> of the SQL Server provider tests, which this project cannot
/// reference; <see cref="Form"/> asserts both replacement counts.
/// </summary>
internal sealed class SqlServerLegacyCopy : IDisposable
{
    public const string DialectFrom = "dialect: postgresql";
    public const string DialectTo = "dialect: sqlserver";
    public const string TimestampFrom = "type: timestamp";
    public const string TimestampTo = "type: datetime2";
    public const string DataSource = "sql";

    public SqlServerLogin Login { get; } = new();
    public string Root { get; }
    public string Variable { get; } = TestSupport.NewConnectionVariable();

    /// <summary>Environment lookup for the runtime: the model commit and this copy's connection variable.</summary>
    public Func<string, string?> Env => n => n == "KARU_MODEL_COMMIT" ? RuntimeFactory.Commit : n == Variable ? Login.ConnectionString : null;

    /// <summary>The storage file text in its SQL Server form; throws unless the sample holds 1 and 3 occurrences of the replaced text.</summary>
    public static string Form(string text)
    {
        Assert.Equal(1, Count(text, DialectFrom));
        Assert.Equal(3, Count(text, TimestampFrom));
        return text.Replace(DialectFrom, DialectTo, StringComparison.Ordinal).Replace(TimestampFrom, TimestampTo, StringComparison.Ordinal);
    }

    private static int Count(string text, string literal) => text.Split(literal).Length - 1;

    private static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }

    /// <param name="storageForm">Apply the SQL Server form of the storage file.</param>
    /// <param name="extraSql">A script run after the fixture (triggers, for instance), in the same login.</param>
    public SqlServerLegacyCopy(bool storageForm = true, string? extraSql = null)
    {
        Root = Path.Combine(TestSupport.NewTempDir(), "legacy-orders");
        try
        {
            CopyDir(Path.Combine(TestSupport.RepoRoot, "samples", "legacy-orders"), Root);
            if (storageForm)
            {
                var storage = Path.Combine(Root, "infra", "storage", "sales.yaml");
                File.WriteAllText(storage, Form(File.ReadAllText(storage)));
            }
            var datasources = Path.Combine(Root, "infra", "datasources.yaml");
            File.WriteAllText(datasources, File.ReadAllText(datasources).TrimEnd('\n') +
                $"\n{DataSource}: {{ dialect: sqlserver, connectionEnv: {Variable}, platformSchema: {Login.Name}_karu }}\n");
            Run(File.ReadAllText(Path.Combine(Root, "fixtures", "sqlserver.sql")));
            if (extraSql is not null) Run(extraSql);
        }
        catch
        {
            Login.Dispose();
            throw;
        }
    }

    /// <summary>Runs a script (batches separated by <c>GO</c> lines) as the login.</summary>
    public void Run(string script)
    {
        using var provider = new SqlServerProvider(Login.ConnectionString);
        using var connection = provider.Connections.Open();
        foreach (var batch in new SqlServerMigrationSessionSql().Batches(script))
        {
            if (string.IsNullOrWhiteSpace(batch)) continue;
            using var cmd = connection.CreateCommand();
            cmd.CommandText = batch;
            cmd.ExecuteNonQuery();
        }
    }

    public string Scalar(string sql)
    {
        using var provider = new SqlServerProvider(Login.ConnectionString);
        using var connection = provider.Connections.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToString(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture)!;
    }

    public void Dispose()
    {
        Login.Dispose();
        try { Directory.Delete(Path.GetDirectoryName(Root)!, true); } catch (IOException) { }
    }
}

/// <summary>
/// <c>samples/legacy-orders</c> over HTTP on SQL Server (add-sqlserver-existing-databases 7.4; sqlserver-dialect "Statement's own
/// row count on SQL Server", storage-mapping "Hard delete", "Join to a mapped target"; data-api record keys). Each test runs the
/// sample, with the storage form and the triggers of the spec, over its own login, signs in as <c>clerk.dev</c> and drops everything.
/// </summary>
public sealed class SqlServerLegacyOrdersApiTests
{
    /// <summary>The spec's triggers: <c>AFTER UPDATE, DELETE</c> on <c>Orders</c> and <c>order_items</c>, no <c>SET NOCOUNT ON</c>, three
    /// audit rows per statement (even when the statement changes no row).</summary>
    private const string Triggers = """
        CREATE TABLE trigger_audit (audit_id int IDENTITY(1,1) PRIMARY KEY, source varchar(20) NOT NULL, note varchar(10) NOT NULL);
        GO
        CREATE TRIGGER orders_audit ON [Orders] AFTER UPDATE, DELETE AS
        INSERT INTO trigger_audit (source, note) VALUES ('Orders', 'a'), ('Orders', 'b'), ('Orders', 'c');
        GO
        CREATE TRIGGER order_items_audit ON order_items AFTER UPDATE, DELETE AS
        INSERT INTO trigger_audit (source, note) VALUES ('order_items', 'a'), ('order_items', 'b'), ('order_items', 'c');
        GO
        """;

    /// <summary>Runs <paramref name="test"/> against the sample started on SQL Server with a signed-in client.</summary>
    private static async Task Run(Func<HttpClient, SqlServerLegacyCopy, Task> test, string? extraSql = null)
    {
        using var copy = new SqlServerLegacyCopy(extraSql: extraSql);
        await using (var app = RuntimeHost.Build(new RuntimeOptions(copy.Root, DataSource: SqlServerLegacyCopy.DataSource),
            TestSupport.Development("--urls", "http://127.0.0.1:0"), null, copy.Env))
        {
            await app.StartAsync();
            try
            {
                var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
                using var client = await TestSupport.SignIn(new HttpClient { BaseAddress = new Uri(address) }, "clerk.dev");
                await test(client, copy);
            }
            finally
            {
                await app.StopAsync();
            }
        }
    }

    private static async Task<JsonElement> Body(HttpResponseMessage response, HttpStatusCode status)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"{(int)response.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement;
    }

    private static object Order(string shipCity, params object[] details) => new
    {
        customer = 1, employee = 1, orderDate = "2024-03-01T09:30:00.000Z", shipCity, details,
    };

    [SqlServerFact]
    public Task Update_on_a_table_with_a_trigger() => Run(async (client, db) =>
    {
        var put = await client.PutAsJsonAsync("/api/data/sales/Order/1", Order("Hamburg"));
        var updated = await Body(put, HttpStatusCode.OK);
        Assert.Equal("Hamburg", updated.GetProperty("shipCity").GetString());
        Assert.Equal("Hamburg", db.Scalar("SELECT ShipCity FROM [Orders] WHERE OrderID = 1"));
        Assert.Equal("Hamburg", (await Body(await client.GetAsync("/api/data/sales/Order/1"), HttpStatusCode.OK)).GetProperty("shipCity").GetString());
        // The trigger did fire: it wrote its three audit rows, which the response must not count as changed rows.
        Assert.Equal("3", db.Scalar("SELECT count(*) FROM trigger_audit WHERE source = 'Orders'"));
        // The other orders are untouched.
        Assert.Equal("Mexico City", db.Scalar("SELECT ShipCity FROM [Orders] WHERE OrderID = 2"));
    }, Triggers);

    [SqlServerFact]
    public Task Missing_row_with_a_trigger() => Run(async (client, db) =>
    {
        var put = await client.PutAsJsonAsync("/api/data/sales/Order/999", Order("Hamburg"));
        Assert.Equal(HttpStatusCode.NotFound, put.StatusCode);
        Assert.Equal("0", db.Scalar("SELECT count(*) FROM [Orders] WHERE OrderID = 999"));
        Assert.Equal("4", db.Scalar("SELECT count(*) FROM [Orders]"));
        Assert.Equal("0", db.Scalar("SELECT count(*) FROM [Orders] WHERE ShipCity = 'Hamburg'"));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/data/sales/Order/999")).StatusCode);
    }, Triggers);

    [SqlServerFact]
    public Task Delete_with_a_trigger() => Run(async (client, db) =>
    {
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync("/api/data/sales/OrderItem/1")).StatusCode);
        Assert.Equal("0", db.Scalar("SELECT count(*) FROM order_items WHERE order_item_id = 1"));
        Assert.Equal("7", db.Scalar("SELECT count(*) FROM order_items"));
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync("/api/data/sales/OrderItem/1")).StatusCode);
        Assert.Equal("7", db.Scalar("SELECT count(*) FROM order_items"));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/data/sales/OrderItem/1")).StatusCode);
        Assert.True(int.Parse(db.Scalar("SELECT count(*) FROM trigger_audit WHERE source = 'order_items'")) >= 3);   // the trigger ran
    }, Triggers);

    [SqlServerFact]
    public Task Sorting_a_list_by_a_nullable_text_column() => Run(async (client, _) =>
    {
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/data/sales/Order",
            new { customer = 1, orderDate = "2024-06-02T10:00:00Z" })).StatusCode);
        var asc = await Body(await client.GetAsync("/api/data/sales/Order?sort=shipCity"), HttpStatusCode.OK);
        Assert.Equal(JsonValueKind.Null, asc.GetProperty("items")[0].GetProperty("shipCity").ValueKind);
        Assert.Equal(["Berlin", "London", "Mexico City"],
            asc.GetProperty("items").EnumerateArray().Skip(1).Select(i => i.GetProperty("shipCity").GetString()));
        var desc = await Body(await client.GetAsync("/api/data/sales/Order?sort=shipCity&dir=desc"), HttpStatusCode.OK);
        Assert.Equal(JsonValueKind.Null, desc.GetProperty("items")[3].GetProperty("shipCity").ValueKind);
        Assert.Equal("Mexico City", desc.GetProperty("items")[0].GetProperty("shipCity").GetString());
    });

    private const string SpeedyExpress = "0b9d2f4e-3c1a-4e7b-9a55-6c1f0d2a7b01";
    private const string UnitedPackage = "5e8c7a12-94d3-4b6f-8f20-a3b1c4d5e602";

    [SqlServerFact]
    public Task Territory_with_a_slash_and_a_comma_is_created_and_read() => Run(async (client, db) =>
    {
        // The list is in byte order (BIN2); a key with a slash, a comma, a plus and a percent sign is an ordinary record.
        var list = await Body(await client.GetAsync("/api/data/sales/Territory?sort=id"), HttpStatusCode.OK);
        Assert.Equal(["A+B %", "EU/WEST,2", "NA-EAST"], list.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetString()));

        var west = await Body(await client.GetAsync("/api/data/sales/Territory/EU%2FWEST%2C2"), HttpStatusCode.OK);
        Assert.Equal("EU/WEST,2", west.GetProperty("id").GetString());
        Assert.Equal("Western Europe", west.GetProperty("description").GetString());
        Assert.Equal(SpeedyExpress, west.GetProperty("shipper").GetProperty("id").GetString());
        Assert.Equal("Speedy Express", west.GetProperty("shipper").GetProperty("display").GetString());

        var created = await Body(await client.PostAsJsonAsync("/api/data/sales/Territory",
            new { id = "N/1,X", description = "North one", shipper = UnitedPackage }), HttpStatusCode.Created);
        Assert.Equal("N/1,X", created.GetProperty("id").GetString());
        Assert.Equal("N/1,X", db.Scalar("SELECT [TerritoryCode] FROM territories WHERE description = 'North one'"));
        var read = await Body(await client.GetAsync("/api/data/sales/Territory/N%2F1%2CX"), HttpStatusCode.OK);
        Assert.Equal("North one", read.GetProperty("description").GetString());
        Assert.Equal("United Package", read.GetProperty("shipper").GetProperty("display").GetString());
        var again = await Body(await client.PostAsJsonAsync("/api/data/sales/Territory", new { id = "N/1,X", description = "Again" }), HttpStatusCode.UnprocessableEntity);
        Assert.Equal("unique", again.GetProperty("errors")[0].GetProperty("code").GetString());
        Assert.Equal("4", db.Scalar("SELECT count(*) FROM territories"));
    });

    [SqlServerFact]
    public Task Shipper_gets_a_lowercase_uuid_from_the_database_default() => Run(async (client, db) =>
    {
        var created = await Body(await client.PostAsJsonAsync("/api/data/sales/Shipper",
            new { companyName = "Cargo Co", phone = "+31 20 555 0100" }), HttpStatusCode.Created);
        var id = created.GetProperty("id").GetString()!;
        Assert.True(Guid.TryParse(id, out var guid));
        Assert.Equal(guid.ToString("D"), id);                 // lowercase, hyphenated
        Assert.Equal(id.ToLowerInvariant(), id);
        Assert.Equal(id, db.Scalar("SELECT LOWER(CAST(shipper_id AS varchar(36))) FROM shippers WHERE company_name = 'Cargo Co'"));
        var read = await Body(await client.GetAsync($"/api/data/sales/Shipper/{id}"), HttpStatusCode.OK);
        Assert.Equal(id, read.GetProperty("id").GetString());
        Assert.Equal("Cargo Co", read.GetProperty("companyName").GetString());

        // A shipper a territory refers to cannot be deleted; an unreferenced one can.
        Assert.Equal(HttpStatusCode.Conflict, (await client.DeleteAsync($"/api/data/sales/Shipper/{SpeedyExpress}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/data/sales/Shipper/{id}")).StatusCode);
        Assert.Equal("3", db.Scalar("SELECT count(*) FROM shippers"));
    });

    [SqlServerFact]
    public Task Put_of_order_1_saves_its_details_by_both_key_columns() => Run(async (client, db) =>
    {
        var order = await Body(await client.GetAsync("/api/data/sales/Order/1"), HttpStatusCode.OK);
        Assert.Equal([1, 2], order.GetProperty("details").EnumerateArray().Select(d => d.GetProperty("product").GetProperty("id").GetInt32()));
        Assert.Equal(DateTimeOffset.Parse("2024-03-01T09:30:00Z"), order.GetProperty("orderDate").GetDateTimeOffset());

        // Keep product 1 with a new quantity, leave product 2 out, add product 3.
        var put = await client.PutAsJsonAsync("/api/data/sales/Order/1", Order("Berlin",
            new { product = 1, quantity = 9 }, new { product = 3, quantity = 4 }));
        await Body(put, HttpStatusCode.OK);
        Assert.Equal("9", db.Scalar("SELECT quantity FROM order_details WHERE order_id = 1 AND product_id = 1"));
        Assert.Equal("4", db.Scalar("SELECT quantity FROM order_details WHERE order_id = 1 AND product_id = 3"));
        Assert.Equal("set", db.Scalar("SELECT CASE WHEN removed_at IS NULL THEN 'null' ELSE 'set' END FROM order_details WHERE order_id = 1 AND product_id = 2"));
        // The soft-delete time is UTC wall-clock time in the datetime2 column, within a minute of now.
        Assert.True(int.Parse(db.Scalar("SELECT ABS(DATEDIFF(second, removed_at, SYSUTCDATETIME())) FROM order_details WHERE order_id = 1 AND product_id = 2")) < 60);
        // Every line of another order is untouched, including the same product.
        Assert.Equal("3", db.Scalar("SELECT quantity FROM order_details WHERE order_id = 2 AND product_id = 1"));
        Assert.Equal("8", db.Scalar("SELECT count(*) FROM order_details WHERE removed_at IS NULL"));
        Assert.Equal("2024-03-01 09:30:00.000", db.Scalar("SELECT CONVERT(varchar(23), OrderDate, 121) FROM [Orders] WHERE OrderID = 1"));
        var after = await Body(await client.GetAsync("/api/data/sales/Order/1"), HttpStatusCode.OK);
        Assert.Equal([1, 3], after.GetProperty("details").EnumerateArray().Select(d => d.GetProperty("product").GetProperty("id").GetInt32()));
    });
}
