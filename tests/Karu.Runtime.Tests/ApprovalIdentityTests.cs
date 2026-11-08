using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Karu.Data.Platform;
using Karu.Metamodel.Infra;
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
        var store = app.Services.GetRequiredService<PlatformUserStore>();
        Assert.Equal(new[] { "dev:manager.dev", "dev:admin.dev" }, directory.ForRole("Manager").Select(u => u.Subject));
        Assert.Empty(directory.ForRole("manager"));
        Assert.Null(directory.Find("dev:Manager.dev"));
        Assert.True(directory.HasRole("dev:manager.dev", "Manager"));
        Assert.False(directory.HasRole("dev:manager.dev", "manager"));
        using var db = fixture.Provider.Connections.Open();
        using var transaction = db.BeginTransaction();
        Assert.Empty(store.ForRole("Manager", directory, db, transaction));
        Assert.Null(store.Find("dev:manager.dev", db, transaction)); // Pre-upgrade cookies need POST again.
        transaction.Rollback();
        var manager = store.Upsert("dev:manager.dev", "manager.dev", null);
        store.Upsert("dev:removed.dev", "removed.dev", null); // Historical persisted subject is not current configuration.
        using var active = db.BeginTransaction();
        Assert.Equal(manager.Id, Assert.Single(store.ForRole("Manager", directory, db, active)).Id);
        Assert.Equal(2, db.QuerySingle<int>("SELECT count(*) FROM karu_user", transaction: active)); // Enumeration did not provision admin.
        var revoked = new DevApproverDirectory(new IdentityDef([new("manager.dev", ["Sales"])]));
        Assert.Empty(store.ForRole("Manager", revoked, db, active));
        Assert.False(revoked.HasRole("dev:manager.dev", "Manager"));
        Assert.Null(revoked.Find("dev:removed.dev"));
        active.Rollback();
    }

    [Fact]
    public void Directory_without_identity_is_empty_and_defensive()
    {
        Assert.Empty(new DevApproverDirectory(null).ForRole("Manager"));
        Assert.Null(new DevApproverDirectory(null).Find("dev:manager.dev"));
        var roles = new List<string> { "Manager" };
        var users = new List<DevUserDef> { new("Case.dev", roles), new("case.dev", ["Sales"]) };
        var directory = new DevApproverDirectory(new(users));
        roles.Clear(); users.Clear();
        Assert.True(directory.HasRole("dev:Case.dev", "Manager"));
        Assert.False(directory.HasRole("dev:case.dev", "Manager"));
        Assert.Equal("Case.dev", directory.Find("dev:Case.dev")!.DisplayName);
        Assert.Equal("dev:Case.dev", DevApproverDirectory.SubjectFor("Case.dev"));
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
        Assert.Equal(new[] { "accessChecks", "user", "devUsers" }, anonymous.EnumerateObject().Select(p => p.Name));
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
        Assert.Equal(new[] { "accessChecks", "user", "devUsers" }, json.EnumerateObject().Select(p => p.Name));
        Assert.Equal("""{"name":"manager.dev","roles":["Manager","Sales"]}""", json.GetProperty("user").GetRawText());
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
