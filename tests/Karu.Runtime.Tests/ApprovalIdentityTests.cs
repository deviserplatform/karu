using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Karu.Data.Platform;
using Microsoft.Extensions.DependencyInjection;

namespace Karu.Runtime.Tests;

public sealed class ApprovalIdentityTests
{
    [Fact] public void Sqlite_role_directory_joins_only_signed_in_current_users_in_transaction() => DirectoryEligibility(false);
    [PostgresFact] public void Postgres_role_directory_joins_only_signed_in_current_users_in_transaction() => DirectoryEligibility(true);

    private static void DirectoryEligibility(bool postgres)
    {
        using var fixture = new PlatformRuntimeFixture(postgres, identity: true);
        using var app = fixture.Build();
        var directory = app.Services.GetRequiredService<IApproverDirectory>();
        Assert.IsType<PlatformUserDirectory>(directory);
        var store = app.Services.GetRequiredService<PlatformUserStore>();
        // Nobody has signed in yet: the directory knows no one, whatever infra/identity.yaml says.
        Assert.Empty(directory.ForRole("Manager"));
        using var db = fixture.Provider.Connections.Open();
        using var transaction = db.BeginTransaction();
        Assert.Empty(store.ForRole("Manager", directory, db, transaction));
        Assert.Null(store.Find("dev:manager.dev", db, transaction)); // Pre-upgrade cookies need POST again.
        transaction.Rollback();
        var manager = store.SignIn("dev:manager.dev", "manager.dev", null, ["Manager", "Sales"]);
        store.SignIn("dev:admin.dev", "admin.dev", null, ["Admin", "Manager"]);
        store.SignIn("dev:removed.dev", "removed.dev", null, ["Sales"]); // Historical persisted subject is not current configuration.
        Assert.Equal(new[] { "dev:manager.dev", "dev:admin.dev" }, directory.ForRole("Manager").Select(u => u.Subject));
        Assert.Empty(directory.ForRole("manager"));
        Assert.Null(directory.Find("dev:Manager.dev"));
        Assert.True(directory.HasRole("dev:manager.dev", "Manager"));
        Assert.False(directory.HasRole("dev:manager.dev", "manager"));
        using (var active = db.BeginTransaction())
        {
            Assert.Equal(new[] { manager.Id }, store.ForRole("Manager", directory, db, active).Take(1).Select(u => u.Id));
            Assert.Equal(3, db.QuerySingle<int>("SELECT count(*) FROM karu_user", transaction: active));
            active.Rollback();
        }
        // A later sign-in replaces the stored roles; the directory follows the table, not the configuration.
        store.SignIn("dev:manager.dev", "manager.dev", null, ["Sales"]);
        using var revoked = db.BeginTransaction();
        Assert.Equal(new[] { "dev:admin.dev" }, store.ForRole("Manager", directory, db, revoked).Select(u => u.Subject));
        Assert.False(directory.HasRole("dev:manager.dev", "Manager"));
        Assert.Equal(new[] { "Sales" }, directory.Find("dev:removed.dev")!.Roles);
        revoked.Rollback();
    }

    [Fact]
    public void Directory_is_defensive_and_ordinal()
    {
        using var db = new PlatformTestDatabase(false);
        db.Sync(RegistrySyncTests.Model());
        var store = new PlatformUserStore(db.Provider, TimeProvider.System);
        var directory = new PlatformUserDirectory(db.Provider, store);
        Assert.Empty(directory.ForRole("Manager"));
        Assert.Null(directory.Find("dev:Case.dev"));
        var roles = new List<string> { "Manager" };
        store.SignIn("dev:Case.dev", "Case.dev", null, roles);
        store.SignIn("dev:case.dev", "case.dev", null, ["Sales"]);
        store.SignIn("dev:norole.dev", "norole.dev", null, []);
        roles.Clear();
        Assert.True(directory.HasRole("dev:Case.dev", "Manager"));
        Assert.False(directory.HasRole("dev:case.dev", "Manager"));
        Assert.Equal("Case.dev", directory.Find("dev:Case.dev")!.DisplayName);
        Assert.Empty(directory.Find("dev:norole.dev")!.Roles); // found with zero roles
        Assert.Equal("dev:Case.dev", DevIdentity.SubjectFor("Case.dev"));
    }

    [Fact] public Task Sqlite_failed_commit_issues_no_cookie_and_retry_succeeds() => FailedCommit(false);
    [PostgresFact] public Task Postgres_failed_commit_issues_no_cookie_and_retry_succeeds() => FailedCommit(true);

    private static async Task FailedCommit(bool postgres)
    {
        using var fixture = new PlatformRuntimeFixture(postgres, identity: true);
        await using var app = fixture.Build();
        await app.StartAsync();
        using var client = new HttpClient(new HttpClientHandler { UseCookies = false }) { BaseAddress = new(app.Urls.Single()) };
        using var db = fixture.Provider.Connections.Open();
        db.Execute("CREATE TABLE failed_sign_in (user_id BIGINT REFERENCES karu_user(id) DEFERRABLE INITIALLY DEFERRED)");
        db.Execute(postgres
            ? "CREATE FUNCTION fail_sign_in() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN INSERT INTO failed_sign_in(user_id) VALUES(-1); RETURN NEW; END $$; CREATE TRIGGER fail_user AFTER INSERT ON karu_user FOR EACH ROW EXECUTE FUNCTION fail_sign_in()"
            : "CREATE TRIGGER fail_user AFTER INSERT ON karu_user BEGIN INSERT INTO failed_sign_in(user_id) VALUES(-1); END");
        var response = await client.PostAsJsonAsync("/api/session", new { user = "manager.dev" });
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        Assert.Equal("""{"errors":[{"field":null,"code":"signInFailed","message":"Sign-in failed; no session was issued."}]}""", await response.Content.ReadAsStringAsync());
        Assert.Equal(0, db.QuerySingle<int>("SELECT count(*) FROM karu_user"));
        Assert.Equal(0, db.QuerySingle<int>("SELECT count(*) FROM failed_sign_in"));
        db.Execute(postgres ? "DROP TRIGGER fail_user ON karu_user" : "DROP TRIGGER fail_user");
        var retry = await client.PostAsJsonAsync("/api/session", new { user = "manager.dev" });
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        Assert.True(retry.Headers.Contains("Set-Cookie"));
        Assert.Equal(1, db.QuerySingle<int>("SELECT count(*) FROM karu_user"));
    }

    [Fact] public Task Sqlite_concurrent_sign_ins_preserve_one_user_and_first_seen() => ConcurrentSignIn(false);
    [PostgresFact] public Task Postgres_concurrent_sign_ins_preserve_one_user_and_first_seen() => ConcurrentSignIn(true);

    private static async Task ConcurrentSignIn(bool postgres)
    {
        using var fixture = new PlatformRuntimeFixture(postgres, identity: true);
        await using var app = fixture.Build();
        await app.StartAsync();
        using var client = new HttpClient(new HttpClientHandler { UseCookies = false }) { BaseAddress = new(app.Urls.Single()) };
        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => client.PostAsJsonAsync("/api/session", new { user = "manager.dev" })));
        foreach (var response in responses)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.Contains("Set-Cookie"));
            response.Dispose();
        }
        var store = app.Services.GetRequiredService<PlatformUserStore>();
        var first = store.Find("dev:manager.dev")!;
        Assert.NotNull(first);
        Assert.Equal(first.Id, (await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => store.Upsert("dev:manager.dev", "manager.dev", null)))))[0].Id);
        var again = store.Find("dev:manager.dev")!;
        Assert.Equal(first.FirstSeenAt, again.FirstSeenAt);
        using var db = fixture.Provider.Connections.Open();
        Assert.Equal(1, db.QuerySingle<int>("SELECT count(*) FROM karu_user"));
    }

    [Fact] public void Sqlite_user_store_preserves_ordinal_subjects_profile_and_utc_milliseconds() => UserStore(false);
    [PostgresFact] public void Postgres_user_store_preserves_ordinal_subjects_profile_and_utc_milliseconds() => UserStore(true);

    private static void UserStore(bool postgres)
    {
        using var db = new PlatformTestDatabase(postgres);
        db.Sync(RegistrySyncTests.Model());
        var instant = new DateTimeOffset(2026, 1, 2, 3, 4, 5, 123, TimeSpan.Zero).AddTicks(4567);
        var clock = new FixedClock(instant);
        var store = new PlatformUserStore(db.Provider, clock);
        Assert.Null(store.Find("dev:Case.dev"));
        var first = store.Upsert("dev:Case.dev", "Original", "old@example.test");
        var distinct = store.Upsert("dev:case.dev", "Lowercase", null);
        Assert.NotEqual(first.Id, distinct.Id);
        clock.Now = instant.AddDays(1);
        var updated = store.Upsert("dev:Case.dev", "Updated", "new@example.test");
        Assert.Equal(first.Id, updated.Id);
        Assert.Equal("Updated", updated.DisplayName);
        Assert.Equal("new@example.test", updated.Email);
        Assert.Equal(new DateTime(2026, 1, 2, 3, 4, 5, 123, DateTimeKind.Utc), updated.FirstSeenAt);
        Assert.Equal(updated.FirstSeenAt.AddDays(1), updated.LastSeenAt);
        Assert.Equal(DateTimeKind.Utc, updated.LastSeenAt.Kind);
        Assert.Equal(updated, store.Find("dev:Case.dev"));
        Assert.Equal("Lowercase", store.Find("dev:case.dev")!.DisplayName);
        Assert.Null(store.Find("DEV:Case.dev"));
        Assert.Throws<ArgumentException>(() => store.Upsert(" ", "Name", null));
        Assert.Throws<ArgumentException>(() => store.Upsert("dev:valid", " ", null));
        using var connection = db.Provider.Connections.Open();
        var native = connection.QuerySingle("SELECT first_seen_at FROM karu_user WHERE subject='dev:Case.dev'");
        if (postgres) Assert.Equal(updated.FirstSeenAt, Assert.IsType<DateTime>((object)native.first_seen_at));
        else Assert.Equal("2026-01-02 03:04:05.123", Assert.IsType<string>((object)native.first_seen_at));
        Assert.Equal(2, connection.QuerySingle<int>("SELECT count(*) FROM karu_user"));
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact] public Task Sqlite_sign_in_persists_only_on_post_and_preserves_session_json() => SignIn(false);
    [PostgresFact] public Task Postgres_sign_in_persists_only_on_post_and_preserves_session_json() => SignIn(true);

    private static async Task SignIn(bool postgres)
    {
        using var fixture = new PlatformRuntimeFixture(postgres, identity: true);
        await using var app = fixture.Build();
        await app.StartAsync();
        using var client = new HttpClient(new HttpClientHandler { UseCookies = false }) { BaseAddress = new(app.Urls.Single()) };
        using var db = fixture.Provider.Connections.Open();
        var anonymous = await client.GetFromJsonAsync<JsonElement>("/api/session");
        Assert.Equal(new[] { "accessChecks", "identity", "user", "devUsers" }, anonymous.EnumerateObject().Select(p => p.Name));
        Assert.Equal(6, anonymous.GetProperty("devUsers").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, anonymous.GetProperty("user").ValueKind);
        using var oldCookie = new HttpRequestMessage(HttpMethod.Get, "/api/session");
        oldCookie.Headers.Add("Cookie", "karu_dev_user=manager.dev");
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(oldCookie)).StatusCode);
        await client.DeleteAsync("/api/session");
        var invalid = await client.PostAsJsonAsync("/api/session", new { user = "MANAGER.dev" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, invalid.StatusCode);
        Assert.False(invalid.Headers.Contains("Set-Cookie"));
        Assert.Equal(0, db.QuerySingle<int>("SELECT count(*) FROM karu_user"));
        using var response = await client.PostAsJsonAsync("/api/session", new { user = "manager.dev" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith("karu_dev_user=manager.dev;", StringComparison.Ordinal));
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(new[] { "accessChecks", "identity", "user", "devUsers" }, json.EnumerateObject().Select(p => p.Name));
        Assert.Equal("""{"name":"manager.dev","roles":["Manager","Sales"]}""", json.GetProperty("user").GetRawText());
        Assert.Equal("dev", json.GetProperty("identity").GetString());
        Assert.Equal(new[] { "Manager", "Sales" }, db.Query<string>("SELECT r.role FROM karu_user_role r JOIN karu_user u ON u.id = r.user_id WHERE u.subject = 'dev:manager.dev' ORDER BY r.role"));
        var first = db.QuerySingle("SELECT * FROM karu_user");
        Assert.Equal("dev:manager.dev", (string)first.subject);
        Assert.Equal("manager.dev", (string)first.display_name);
        Assert.Null((object?)first.email);
        await Task.Delay(25);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/session", new { user = "manager.dev" })).StatusCode);
        var again = db.QuerySingle("SELECT * FROM karu_user");
        Assert.Equal((long)first.id, (long)again.id);
        Assert.Equal((object)first.first_seen_at, (object)again.first_seen_at);
        Assert.NotEqual((object)first.last_seen_at, (object)again.last_seen_at);
        Assert.Equal(1, db.QuerySingle<int>("SELECT count(*) FROM karu_user"));
    }
}
