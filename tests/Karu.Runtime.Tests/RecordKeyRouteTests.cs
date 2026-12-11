using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>fixtures/record-keys without roles on a real Kestrel listener: the raw request target is what a client
/// sent, which the in-process TestServer does not keep (it hands over the decoded path).</summary>
public sealed class RecordKeyKestrelFixture : IAsyncLifetime
{
    private WebApplication? _app;

    public string Root { get; private set; } = "";
    public HttpClient Client { get; private set; } = null!;
    public int Port { get; private set; }

    public async Task InitializeAsync()
    {
        Root = TestSupport.CopyFixture("record-keys");
        TestSupport.Migrate(Root);
        _app = RuntimeHost.Build(new(Root), ["--urls", "http://127.0.0.1:0"], b => b.ClearProviders(),
            name => name == "KARU_MODEL_COMMIT" ? RuntimeFactory.Commit : null);
        await _app.StartAsync();
        var address = new Uri(_app.Urls.Single());
        Port = address.Port;
        Client = new HttpClient { BaseAddress = address };
    }

    public async Task DisposeAsync()
    {
        Client?.Dispose();
        if (_app is not null) await _app.DisposeAsync();
        try { Directory.Delete(Path.GetDirectoryName(Root)!, true); } catch (IOException) { }
    }

    /// <summary>One request with the target written byte for byte, for escapes a <see cref="Uri"/> would rewrite.</summary>
    public async Task<(HttpStatusCode Status, string Body)> Raw(string method, string target, string? json = null)
    {
        using var tcp = new TcpClient();
        await tcp.ConnectAsync("127.0.0.1", Port);
        var stream = tcp.GetStream();
        var body = json is null ? [] : Encoding.UTF8.GetBytes(json);
        var head = $"{method} {target} HTTP/1.1\r\nHost: 127.0.0.1\r\nConnection: close\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
        await stream.WriteAsync(body);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer);
        var text = Encoding.UTF8.GetString(buffer.ToArray());
        var status = (HttpStatusCode)int.Parse(text.Split(' ')[1]);
        var split = text.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        var payload = text[(split + 4)..];
        // The body may be chunked: keep the chunk text, which holds the JSON whole for these small answers.
        if (text.Contains("Transfer-Encoding: chunked", StringComparison.OrdinalIgnoreCase))
        {
            var lines = payload.Split("\r\n");
            payload = string.Concat(lines.Where((_, i) => i % 2 == 1));
        }
        return (status, payload);
    }
}

/// <summary>Task 14.1: record keys in URLs (design D10; record-keys "Keys in URLs", data-api "Read by a string key with a
/// slash"). Every request goes over HTTP with the path escaped as a client escapes it, over fixtures/record-keys without
/// roles. GET, PUT, DELETE and the command route read the raw segment.</summary>
public sealed class RecordKeyRouteTests(RecordKeyKestrelFixture server) : IClassFixture<RecordKeyKestrelFixture>
{
    private const string Territories = "/api/data/sales/Territory";

    private readonly RecordKeyApi _api = new(server.Client);

    private async Task<string> Seed(string id)
    {
        var created = await _api.Post(Territories, new { id, name = $"Territory {id}" });
        // The fixture is shared by the tests of this class: a key that exists is the one an earlier test made.
        Assert.True(created.Status == HttpStatusCode.Created || created.Text.Contains("already exists"), created.Text);
        return id;
    }

    private async Task AssertReads(string id, string path)
    {
        var reply = await _api.Get(path);
        Assert.True(reply.Status == HttpStatusCode.OK, $"{path}: {reply.Text}");
        Assert.Equal(id, reply.Body.GetProperty("id").GetString());
        Assert.Equal($"Territory {id}", reply.Body.GetProperty("name").GetString());
    }

    private async Task AssertUnknown(string entity, string path, string shownId)
    {
        var reply = await _api.Get(path);
        Assert.Equal((HttpStatusCode.NotFound, RecordKeyApi.NotFound(entity, shownId)), (reply.Status, reply.Text));
    }

    [Fact]
    public async Task Slash_and_its_escape_stay_distinct()
    {
        await Seed("A/B");
        await Seed("A%2FB");

        await AssertReads("A/B", $"{Territories}/A%2FB");
        await AssertReads("A%2FB", $"{Territories}/A%252FB");
        // The unescaped slash is a longer path, which is no record route.
        var longer = await _api.Get($"{Territories}/A/B");
        Assert.Equal(HttpStatusCode.NotFound, longer.Status);
        Assert.Equal("notFound", longer.Error.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Plus_space_comma_and_non_ASCII()
    {
        var keys = new[] { "A+B", "A B", "A,B", "Zürich", "50%", "a?b", "a#b", "ü/+ %,x" };
        foreach (var key in keys) await Seed(key);
        // As `encodeURIComponent` writes them.
        foreach (var key in keys) await AssertReads(key, $"{Territories}/{Uri.EscapeDataString(key)}");
        // A plus in a path stays a plus; only %20 is a space.
        await AssertReads("A+B", $"{Territories}/A+B");
        await AssertReads("A,B", $"{Territories}/A,B");
        await AssertReads("A B", $"{Territories}/A%20B");
        await AssertReads("Zürich", $"{Territories}/Z%C3%BCrich");
        await AssertReads("Zürich", $"{Territories}/Z%c3%bcrich");
        // Lowercase hex digits and unneeded escapes decode the same way.
        await AssertReads("A,B", $"{Territories}/A%2CB");
        await AssertReads("A+B", $"{Territories}/A%2bB");
        await AssertReads("A+B", $"{Territories}/%41%2BB");
        // A+B is not A B.
        await AssertUnknown("Territory", $"{Territories}/A%2BC", "A+C");
    }

    [Theory]
    [InlineData("%zz")]
    [InlineData("A%zzB")]
    [InlineData("%")]
    [InlineData("A%2")]
    [InlineData("%FF")]
    [InlineData("%C3")]
    [InlineData("%C3%28")]
    public async Task A_malformed_escape_is_an_unknown_record(string segment)
    {
        // Keys whose text looks like the malformed escapes exist, and are still not what the segment names.
        await Seed("A%zzB");
        await Seed("%FF");
        foreach (var method in new[] { "GET", "PUT", "DELETE" })
        {
            var (status, body) = await server.Raw(method, $"{Territories}/{segment}", method == "PUT" ? """{"name":"x"}""" : null);
            Assert.True(status == HttpStatusCode.NotFound, $"{method} {segment}: {(int)status} {body}");
            Assert.Contains("\"code\":\"notFound\"", body);
        }
        var (commandStatus, _) = await server.Raw("POST", $"/api/command/sales/NoteRegion/{segment}", "{}");
        Assert.Equal(HttpStatusCode.NotFound, commandStatus);
        await AssertReads("%FF", $"{Territories}/%25FF");
        await AssertReads("A%zzB", $"{Territories}/A%25zzB");
    }

    [Fact]
    public async Task Put_and_delete_use_the_raw_segment()
    {
        await Seed("P/Q");
        await Seed("P%2FQ");

        var put = await _api.Put($"{Territories}/P%252FQ", new { name = "Escaped" });
        Assert.True(put.Status == HttpStatusCode.OK, put.Text);
        Assert.Equal("P%2FQ", put.Body.GetProperty("id").GetString());
        Assert.Equal("Escaped", put.Body.GetProperty("name").GetString());
        Assert.Equal("Territory P/Q", (await _api.Get($"{Territories}/P%2FQ")).Body.GetProperty("name").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await _api.Delete($"{Territories}/P%252FQ")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await _api.Get($"{Territories}/P%252FQ")).Status);
        await AssertReads("P/Q", $"{Territories}/P%2FQ");
        Assert.Equal(HttpStatusCode.NoContent, (await _api.Delete($"{Territories}/P%2FQ")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await _api.Delete($"{Territories}/P%2FQ")).Status);
    }

    [Fact]
    public async Task A_trailing_slash_or_a_blank_segment_is_not_a_record()
    {
        await Seed("T1");
        Assert.Equal(HttpStatusCode.NotFound, (await _api.Get($"{Territories}/T1/")).Status);
        await AssertUnknown("Territory", $"{Territories}/%20", " ");
    }

    [Fact]
    public async Task A_query_string_is_not_part_of_the_key()
    {
        await Seed("Q1");
        await AssertReads("Q1", $"{Territories}/Q1?x=a/b");
        await AssertReads("Q1", $"{Territories}/Q1?id=other");
    }

    [Fact]
    public async Task The_command_route_reads_a_string_key_from_the_raw_segment()
    {
        var created = await _api.Post("/api/data/sales/Depot", new { id = "EU/WEST", name = "Hub" });
        Assert.True(created.Status == HttpStatusCode.Created || created.Text.Contains("already exists"), created.Text);
        var command = await _api.Post("/api/command/sales/AnnotateDepot/EU%2FWEST", new { requestKey = "route-1", text = "via route" });
        Assert.True(command.Status == HttpStatusCode.OK, command.Text);
        Assert.Equal(("EU/WEST", "via route"), (command.Body.GetProperty("id").GetString(), command.Body.GetProperty("note").GetString()));
        // The same text unescaped is a longer path; a malformed escape is no record.
        Assert.Equal(HttpStatusCode.NotFound, (await _api.Post("/api/command/sales/AnnotateDepot/EU/WEST", new { requestKey = "route-2", text = "x" })).Status);
        var (status, _) = await server.Raw("POST", "/api/command/sales/AnnotateDepot/EU%2", """{"requestKey":"route-3","text":"x"}""");
        Assert.Equal(HttpStatusCode.NotFound, status);
    }

    [Fact]
    public async Task An_integer_key_is_canonical_in_a_url()
    {
        var region = await _api.Post("/api/data/sales/Region", new { id = 7, name = "Seven" });
        Assert.Equal(HttpStatusCode.Created, region.Status);
        Assert.Equal(7, (await _api.Get("/api/data/sales/Region/7")).Body.GetProperty("id").GetInt64());
        foreach (var segment in new[] { "007", "+7", "7.0", "0", "-7", "0x7", "%37%20", "7%20", "abc", "99999999999999999999" })
        {
            var reply = await _api.Get($"/api/data/sales/Region/{segment}");
            Assert.True(reply.Status == HttpStatusCode.NotFound, $"{segment}: {reply.Text}");
            Assert.Equal("notFound", reply.Error.GetProperty("code").GetString());
            Assert.Equal(HttpStatusCode.NotFound, (await _api.Put($"/api/data/sales/Region/{segment}", new { name = "x" })).Status);
            Assert.Equal(HttpStatusCode.NotFound, (await _api.Delete($"/api/data/sales/Region/{segment}")).Status);
        }
        Assert.Equal("Seven", (await _api.Get("/api/data/sales/Region/7")).Body.GetProperty("name").GetString());
    }

    [Fact]
    public async Task The_command_route_reads_the_raw_segment()
    {
        await _api.Post("/api/data/sales/Region", new { id = 8, name = "Eight" });
        var run = await _api.Post("/api/command/sales/NoteRegion/8", new { text = "ok" });
        Assert.True(run.Status == HttpStatusCode.OK, run.Text);
        Assert.Equal("ok", run.Body.GetProperty("note").GetString());
        Assert.Equal(8, run.Body.GetProperty("id").GetInt64());
        // `%38` is the digit 8 once unescaped; a leading zero or an escape that is not a digit is no key.
        var escaped = await _api.Post("/api/command/sales/NoteRegion/%38", new { text = "escaped" });
        Assert.True(escaped.Status == HttpStatusCode.OK, escaped.Text);
        Assert.Equal("escaped", escaped.Body.GetProperty("note").GetString());
        foreach (var segment in new[] { "008", "%zz", "8%20", "+8" })
        {
            var reply = await _api.Post($"/api/command/sales/NoteRegion/{segment}", new { text = "no" });
            Assert.True(reply.Status == HttpStatusCode.NotFound, $"{segment}: {reply.Text}");
            Assert.Equal("notFound", reply.Error.GetProperty("code").GetString());
        }
        Assert.Equal("escaped", (await _api.Get("/api/data/sales/Region/8")).Body.GetProperty("note").GetString());
    }

    [Theory]
    [InlineData("A%2FB", "A/B")]
    [InlineData("A%252FB", "A%2FB")]
    [InlineData("A+B", "A+B")]
    [InlineData("A%20B", "A B")]
    [InlineData("Z%C3%BCrich", "Zürich")]
    [InlineData("50%25", "50%")]
    [InlineData("%2F", "/")]
    public void TryUnescape_decodes_once(string segment, string expected)
    {
        Assert.True(RecordKeyRoute.TryUnescape(segment, out var text));
        Assert.Equal(expected, text);
    }

    [Theory]
    [InlineData("%")]
    [InlineData("%z")]
    [InlineData("%zz")]
    [InlineData("50%2")]
    [InlineData("%FF")]
    [InlineData("%C3%28")]
    public void TryUnescape_refuses_a_malformed_escape(string segment) => Assert.False(RecordKeyRoute.TryUnescape(segment, out _));
}
