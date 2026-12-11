using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>fixtures/composite-keys on a real Kestrel listener (SQLite, or a fresh PostgreSQL schema): the raw request
/// target is what a client sent, which the in-process TestServer does not keep (it hands over the decoded path, so a
/// <c>%2F</c> would be a path separator).</summary>
public abstract class CompositeKeyKestrelFixture(bool postgres) : IAsyncLifetime
{
    private WebApplication? _app;
    private PgSchema? _schema;

    public string Root { get; private set; } = "";
    public HttpClient Client { get; private set; } = null!;
    public int Port { get; private set; }

    public async Task InitializeAsync()
    {
        // Without KARU_TEST_POSTGRES the PostgreSQL facts skip; they must not fail on the fixture first.
        if (postgres && PgSchema.ServerConnectionString is null) return;
        var variable = TestSupport.NewConnectionVariable();
        Root = TestSupport.CopyFixture("composite-keys", m =>
        {
            if (!postgres) return;
            var file = Path.Combine(m, "infra", "datasources.yaml");
            File.WriteAllText(file, File.ReadAllText(file).Replace("KARU_POSTGRES_CONNECTION", variable));
        });
        string[] args = ["--urls", "http://127.0.0.1:0"];
        var datasource = postgres ? "postgres" : null;
        if (postgres)
        {
            _schema = new PgSchema();
            TestSupport.MigratePostgres(Root, _schema.ConnectionString);
        }
        else TestSupport.Migrate(Root);
        _app = RuntimeHost.Build(new RuntimeOptions(Root, DataSource: datasource), args, b => b.ClearProviders(),
            name => name == "KARU_MODEL_COMMIT" ? RuntimeFactory.Commit : name == variable ? _schema?.ConnectionString : null);
        await _app.StartAsync();
        var address = new Uri(_app.Urls.Single());
        Port = address.Port;
        Client = new HttpClient { BaseAddress = address };
    }

    public async Task DisposeAsync()
    {
        Client?.Dispose();
        if (_app is not null) await _app.DisposeAsync();
        _schema?.Dispose();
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
        return ((HttpStatusCode)int.Parse(text.Split(' ')[1]), text[(text.IndexOf("\r\n\r\n", StringComparison.Ordinal) + 4)..]);
    }
}

public sealed class CompositeKeyKestrelSqlite() : CompositeKeyKestrelFixture(false);

public sealed class CompositeKeyKestrelPostgres() : CompositeKeyKestrelFixture(true);

/// <summary>Add-composite-keys task 6.1, the escaping half: a composite key whose string part has a comma and a slash,
/// percent-escaped as <c>encodeURIComponent</c> writes it, round-trips through GET, PUT and DELETE; a malformed or
/// wrong-shaped segment is an unknown record. Over fixtures/composite-keys without roles.</summary>
public sealed class CompositeKeyRouteTests(CompositeKeyKestrelSqlite server) : IClassFixture<CompositeKeyKestrelSqlite>
{
    [Fact]
    public Task A_key_part_with_a_comma_and_a_slash_round_trips() => CompositeKeyApiCases.CommaAndSlash(new RecordKeyApi(server.Client));

    [Fact]
    public Task A_malformed_escape_in_a_composite_segment_is_an_unknown_record() => CompositeKeyApiCases.MalformedSegments(server);
}

/// <summary>The cases of <see cref="CompositeKeyRouteTests"/> on PostgreSQL.</summary>
public sealed class PostgresCompositeKeyRouteTests(CompositeKeyKestrelPostgres server) : IClassFixture<CompositeKeyKestrelPostgres>
{
    [PostgresFact]
    public Task A_key_part_with_a_comma_and_a_slash_round_trips() => CompositeKeyApiCases.CommaAndSlash(new RecordKeyApi(server.Client));

    [PostgresFact]
    public Task A_malformed_escape_in_a_composite_segment_is_an_unknown_record() => CompositeKeyApiCases.MalformedSegments(server);
}
