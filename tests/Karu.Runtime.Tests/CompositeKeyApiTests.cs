using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Karu.Runtime.Tests;

/// <summary>Runtime over a temp copy of fixtures/composite-keys (Order with a generated key; OrderLine keyed by
/// [order, product], unreferenced, so it has its own routes), SQLite, no roles.</summary>
public sealed class CompositeKeyRuntimeFactory() : RuntimeFactory(null, "composite-keys");

/// <summary>fixtures/composite-keys on a fresh PostgreSQL schema, started with <c>--datasource postgres</c>.</summary>
public sealed class PgCompositeKeyRuntimeFactory : WebApplicationFactory<Program>
{
    private readonly PgSchema _schema;

    public string ModelFolder { get; }

    public PgCompositeKeyRuntimeFactory()
    {
        var variable = TestSupport.NewConnectionVariable();
        ModelFolder = TestSupport.CopyFixture("composite-keys", m =>
        {
            var file = Path.Combine(m, "infra", "datasources.yaml");
            var text = File.ReadAllText(file);
            Assert.Contains("KARU_POSTGRES_CONNECTION", text);
            File.WriteAllText(file, text.Replace("KARU_POSTGRES_CONNECTION", variable));
        });
        _schema = new PgSchema();
        try
        {
            TestSupport.MigratePostgres(ModelFolder, _schema.ConnectionString);
            using (TestSupport.SetEnv(
                ("KARU_MODEL", ModelFolder), ("KARU_DATABASE", null), ("KARU_WEB_ROOT", null), ("KARU_DATASOURCE", null),
                ("KARU_MODEL_COMMIT", RuntimeFactory.Commit), (variable, _schema.ConnectionString)))
            {
                _ = Server; // build now, while the environment is set
            }
        }
        catch
        {
            _schema.Dispose();
            throw;
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.UseSetting("datasource", "postgres");

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        _schema.Dispose();
        try { Directory.Delete(Path.GetDirectoryName(ModelFolder)!, true); } catch (IOException) { }
    }
}

/// <summary>Add-composite-keys task 6.1 over HTTP: a composite key in a detail URL, and one whose string part has a comma
/// and a slash, round-trips through GET, PUT and DELETE (composite-keys "Get an order line by its composite key").
/// The cases run on SQLite here and on PostgreSQL in <see cref="PostgresCompositeKeyApiTests"/>.</summary>
public sealed class CompositeKeyApiTests
{
    [Fact]
    public async Task A_composite_key_round_trips_through_get_put_and_delete()
    {
        using var factory = new CompositeKeyRuntimeFactory();
        await CompositeKeyApiCases.RoundTrip(new RecordKeyApi(factory.CreateClient()));
    }

    [Fact]
    public async Task Wrong_shaped_keys_are_unknown_records_and_a_key_part_is_read_only()
    {
        using var factory = new CompositeKeyRuntimeFactory();
        await CompositeKeyApiCases.Refusals(new RecordKeyApi(factory.CreateClient()));
    }
}

internal static class CompositeKeyApiCases
{
    private const string Lines = "/api/data/sales/OrderLine";

    private static async Task<long> NewOrder(RecordKeyApi api)
    {
        var order = await api.Post("/api/data/sales/Order", new { customer = "ACME" });
        Assert.True(order.Status == HttpStatusCode.Created, order.Text);
        return order.Body.GetProperty("id").GetInt64();
    }

    private static async Task<RecordKeyReply> NewLine(RecordKeyApi api, long order, string product, int quantity = 5)
    {
        var line = await api.Post(Lines, new { order, product, quantity });
        Assert.True(line.Status == HttpStatusCode.Created, line.Text);
        return line;
    }

    /// <summary>The URL segment of a key as a client writes it: <c>encodeURIComponent</c> of the key text.</summary>
    internal static string Segment(string keyText) => Uri.EscapeDataString(keyText);

    public static async Task RoundTrip(RecordKeyApi api)
    {
        var order = await NewOrder(api);
        var created = await NewLine(api, order, "11");
        Assert.Equal($"{order},11", created.Body.GetProperty("id").GetString());
        var url = $"{Lines}/{Segment($"{order},11")}";

        var read = await api.Get(url);
        Assert.True(read.Status == HttpStatusCode.OK, read.Text);
        Assert.Equal($"{order},11", read.Body.GetProperty("id").GetString());
        Assert.Equal("11", read.Body.GetProperty("product").GetString());
        Assert.Equal(5, read.Body.GetProperty("quantity").GetInt32());
        Assert.Equal(order, read.Body.GetProperty("order").GetProperty("id").GetInt64());
        // The unescaped comma is the same key.
        Assert.Equal(HttpStatusCode.OK, (await api.Get($"{Lines}/{order},11")).Status);

        var put = await api.Put(url, new { quantity = 9 });
        Assert.True(put.Status == HttpStatusCode.OK, put.Text);
        Assert.Equal(9, put.Body.GetProperty("quantity").GetInt32());
        Assert.Equal(9, (await api.Get(url)).Body.GetProperty("quantity").GetInt32());

        var otherOrder = await NewOrder(api);
        await NewLine(api, otherOrder, "11", 2);
        Assert.Equal(HttpStatusCode.NoContent, (await api.Delete(url)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await api.Get(url)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await api.Delete(url)).Status);
        // Only that line went.
        Assert.Equal(2, (await api.Get($"{Lines}/{Segment($"{otherOrder},11")}")).Body.GetProperty("quantity").GetInt32());
    }

    public static async Task CommaAndSlash(RecordKeyApi api)
    {
        var order = await NewOrder(api);
        const string product = "A/B,C";
        var created = await NewLine(api, order, product);
        // The comma inside a part is written %2C in the key text; the URL escapes that text again.
        var text = $"{order},A/B%2CC";
        Assert.Equal(text, created.Body.GetProperty("id").GetString());
        await NewLine(api, order, "A", 1);
        var url = $"{Lines}/{Segment(text)}";
        Assert.Equal($"{Lines}/{order}%2CA%2FB%252CC", url);

        var read = await api.Get(url);
        Assert.True(read.Status == HttpStatusCode.OK, read.Text);
        Assert.Equal(product, read.Body.GetProperty("product").GetString());
        Assert.Equal(5, read.Body.GetProperty("quantity").GetInt32());

        var put = await api.Put(url, new { quantity = 7 });
        Assert.True(put.Status == HttpStatusCode.OK, put.Text);
        Assert.Equal(product, put.Body.GetProperty("product").GetString());
        Assert.Equal(7, (await api.Get(url)).Body.GetProperty("quantity").GetInt32());

        Assert.Equal(HttpStatusCode.NoContent, (await api.Delete(url)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await api.Get(url)).Status);
        // The line named A is a different key and stays.
        Assert.Equal(1, (await api.Get($"{Lines}/{Segment($"{order},A")}")).Body.GetProperty("quantity").GetInt32());
        // Listed, the one remaining line carries its composite text as its id.
        var list = await api.Get(Lines);
        // (The fixture of a route class is shared, so only this order's lines count.)
        Assert.Equal([$"{order},A"], list.Body.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetString()!)
            .Where(id => id.StartsWith($"{order},", StringComparison.Ordinal)));
    }

    public static async Task Refusals(RecordKeyApi api)
    {
        var order = await NewOrder(api);
        await NewLine(api, order, "11");
        // One part, three parts, a non-integer order part and an empty part are no key of this entity.
        foreach (var key in new[] { "11", $"{order},11,1", "x,11", $"{order},", $",11", $"{order},11%" })
            Assert.Equal(HttpStatusCode.NotFound, (await api.Get($"{Lines}/{Segment(key)}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await api.Get($"{Lines}/{Segment($"{order},12")}")).Status);

        var url = $"{Lines}/{Segment($"{order},11")}";
        var changed = await api.Put(url, new { product = "12", quantity = 1 });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, changed.Status);
        Assert.Equal(("product", "readOnly"),
            (changed.Error.GetProperty("field").GetString()!, changed.Error.GetProperty("code").GetString()!));
        Assert.Equal("11", (await api.Get(url)).Body.GetProperty("product").GetString());
    }

    public static async Task MalformedSegments(CompositeKeyKestrelFixture server)
    {
        var api = new RecordKeyApi(server.Client);
        var order = await NewOrder(api);
        await NewLine(api, order, "A%zz");
        // The part is written A%25zz; a bare % or a lone escape in the segment is no key.
        Assert.Equal(HttpStatusCode.OK, (await api.Get($"{Lines}/{Segment($"{order},A%25zz")}")).Status);
        foreach (var segment in new[] { $"{order}%2CA%zz", $"{order}%2CA%2", "%", $"{order}%2C%FF" })
            foreach (var method in new[] { "GET", "PUT", "DELETE" })
            {
                var (status, body) = await server.Raw(method, $"{Lines}/{segment}", method == "PUT" ? """{"quantity":1}""" : null);
                Assert.True(status == HttpStatusCode.NotFound, $"{method} {segment}: {(int)status} {body}");
                Assert.Contains("\"code\":\"notFound\"", body);
            }
    }
}
