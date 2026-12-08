using System.Data.Common;
using Dapper;
using Karu.Data.Platform;
using Xunit;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>The stored user role set: <c>PlatformUserStore.SignIn</c>, <c>RolesOf</c> and <c>UsersWithRole</c>.</summary>
public sealed class UserRoleStoreTests
{
    sealed class Clock(DateTimeOffset start) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = start;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    static readonly DateTimeOffset T0 = new(2026, 3, 1, 8, 0, 0, 123, TimeSpan.Zero);

    sealed class Fx : IDisposable
    {
        readonly PgSchema _schema = new();
        public Fx() => new PlatformMigrationRunner(_schema.Provider.PlatformMigrations).Initialize();
        public Karu.Data.PostgreSql.PostgreSqlProvider Provider => _schema.Provider;
        public DbConnection Open() => _schema.Open();
        public PlatformUserStore SecondStore() => new(_schema.NewProvider());
        public int Count(string table) { using var db = Open(); return db.QuerySingle<int>($"SELECT count(*) FROM {table}"); }
        public void InstallRoleBomb(string role)
        {
            using var db = Open();
            db.Execute("CREATE FUNCTION karu_role_bomb() RETURNS trigger AS $$ BEGIN IF NEW.role = '" + role + "' THEN RAISE EXCEPTION 'bomb'; END IF; RETURN NEW; END $$ LANGUAGE plpgsql");
            db.Execute("CREATE TRIGGER karu_role_bomb BEFORE INSERT ON karu_user_role FOR EACH ROW EXECUTE FUNCTION karu_role_bomb()");
        }
        public void Dispose() => _schema.Dispose();
    }

    static Fx New() => new();

    static IReadOnlyList<string> Roles(PlatformUserStore store, DbConnection db, long id) => store.RolesOf(id, db);

    [PostgresFact]
    public void SignIn_replaces_the_roles_and_keeps_the_user_id_and_first_seen_at()
    {
        using var fx = New();
        var clock = new Clock(T0);
        var store = new PlatformUserStore(fx.Provider, clock);
        var first = store.SignIn("dev:manager.dev", "Manager Dev", null, ["Manager", "Sales"]);
        using var db = fx.Open();
        Assert.Equal(["Manager", "Sales"], Roles(store, db, first.Id));

        clock.Now = T0.AddMinutes(5);
        var second = store.SignIn("dev:manager.dev", "Manager Dev", "m@example.test", ["Sales", "Support", "Sales"]);

        Assert.Equal(first.Id, second.Id);
        Assert.Equal(first.FirstSeenAt, second.FirstSeenAt);
        Assert.Equal(T0.UtcDateTime, second.FirstSeenAt);
        Assert.Equal(T0.AddMinutes(5).UtcDateTime, second.LastSeenAt);
        Assert.Equal("m@example.test", second.Email);
        Assert.Equal(["Sales", "Support"], Roles(store, db, first.Id));
        Assert.Equal(2, db.QuerySingle<int>("SELECT count(*) FROM karu_user_role"));
        Assert.Equal(1, db.QuerySingle<int>("SELECT count(*) FROM karu_user"));

        store.SignIn("dev:manager.dev", "Manager Dev", null, []);
        Assert.Empty(Roles(store, db, first.Id));
        Assert.Equal(1, db.QuerySingle<int>("SELECT count(*) FROM karu_user"));
    }

    [PostgresFact]
    public void SignIn_refuses_System_and_empty_roles_before_any_sql()
    {
        using var fx = New();
        var store = new PlatformUserStore(fx.Provider);
        foreach (var bad in new[] { "System", "" })
        {
            var error = Assert.Throws<ArgumentException>(() => store.SignIn("dev:x", "X", null, ["Manager", bad]));
            Assert.Equal("roles", error.ParamName);
        }
        Assert.Throws<ArgumentException>(() => store.SignIn("dev:x", "X", null, [null!]));
        Assert.Null(store.Find("dev:x"));
        Assert.Equal(0, fx.Count("karu_user"));
        // Case is data: 'system' is a valid role.
        var user = store.SignIn("dev:x", "X", null, ["system"]);
        using var db = fx.Open();
        Assert.Equal(["system"], Roles(store, db, user.Id));
    }

    [PostgresFact]
    public void A_failing_role_insert_rolls_back_the_user_upsert_and_the_old_roles()
    {
        using var fx = New();
        var clock = new Clock(T0);
        var store = new PlatformUserStore(fx.Provider, clock);
        var kept = store.SignIn("dev:a", "A", null, ["Manager"]);
        fx.InstallRoleBomb("Boom");
        clock.Now = T0.AddHours(1);

        Assert.ThrowsAny<DbException>(() => store.SignIn("dev:new", "New", null, ["Sales", "Boom"]));
        Assert.Null(store.Find("dev:new"));
        Assert.ThrowsAny<DbException>(() => store.SignIn("dev:a", "Changed", "x@example.test", ["Sales", "Boom"]));

        using var db = fx.Open();
        var after = store.Find("dev:a")!;
        Assert.Equal(kept, after);
        Assert.Equal(["Manager"], Roles(store, db, kept.Id));
        Assert.Equal(1, fx.Count("karu_user"));
        Assert.Equal(1, fx.Count("karu_user_role"));
    }

    [PostgresFact]
    public async Task Concurrent_sign_ins_of_one_new_subject_leave_one_user_with_the_roles_of_one_sign_in()
    {
        using var fx = New();
        for (var round = 0; round < 5; round++)
        {
            var subject = "dev:race" + round;
            var storeA = new PlatformUserStore(fx.Provider);
            var storeB = fx.SecondStore();
            using var barrier = new Barrier(2);
            Task<PlatformUser> Run(PlatformUserStore store, string[] roles) => Task.Run(() =>
            {
                barrier.SignalAndWait(TimeSpan.FromSeconds(10));
                return store.SignIn(subject, "Racer", null, roles);
            });
            var a = Run(storeA, ["Manager", "Sales"]);
            var b = Run(storeB, ["Sales", "Support"]);
            var users = await Task.WhenAll(a, b).WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Equal(users[0].Id, users[1].Id);

            using var db = fx.Open();
            Assert.Equal(1, db.QuerySingle<int>("SELECT count(*) FROM karu_user WHERE subject=@subject", new { subject }));
            var roles = Roles(storeA, db, users[0].Id);
            Assert.True(roles.SequenceEqual(["Manager", "Sales"]) || roles.SequenceEqual(["Sales", "Support"]), string.Join(",", roles));
        }
    }

    [PostgresFact]
    public void RolesOf_is_ordinal_and_UsersWithRole_keeps_case_and_orders_by_id()
    {
        using var fx = New();
        var store = new PlatformUserStore(fx.Provider);
        var zed = store.SignIn("dev:zed", "Zed", null, ["b", "B", "a", "Z", "Manager"]);
        var amy = store.SignIn("dev:amy", "Amy", null, ["manager"]);
        var mia = store.SignIn("dev:mia", "Mia", null, ["Manager", "Sales"]);
        using var db = fx.Open();

        Assert.Equal(["B", "Manager", "Z", "a", "b"], store.RolesOf(zed.Id, db));
        Assert.Equal(["manager"], store.RolesOf(amy.Id, db));
        Assert.Empty(store.RolesOf(long.MaxValue, db));

        Assert.Equal([zed.Id, mia.Id], store.UsersWithRole("Manager", db).Select(user => user.Id));
        Assert.Equal(["dev:zed", "dev:mia"], store.UsersWithRole("Manager", db).Select(user => user.Subject));
        Assert.Equal([amy.Id], store.UsersWithRole("manager", db).Select(user => user.Id));
        Assert.Empty(store.UsersWithRole("MANAGER", db));
        Assert.Empty(store.UsersWithRole("Nobody", db));
        Assert.True(zed.Id < amy.Id && amy.Id < mia.Id);
    }

    [PostgresFact]
    public void UsersWithRole_in_a_caller_transaction_sees_its_uncommitted_sign_in()
    {
        using var fx = New();
        var store = new PlatformUserStore(fx.Provider);
        var committed = store.SignIn("dev:first", "First", null, ["Manager"]);
        using var db = fx.Open();
        using var transaction = db.BeginTransaction();
        var upsert = fx.Provider.PlatformSql.UpsertUser("dev:second", "Second", null, T0.UtcDateTime);
        var id = db.QuerySingle<long>(upsert.Sql, upsert.Parameters, transaction);
        var insert = fx.Provider.PlatformSql.InsertUserRole(id, "Manager");
        db.Execute(insert.Sql, insert.Parameters, transaction);

        Assert.Equal([committed.Id, id], store.UsersWithRole("Manager", db, transaction).Select(user => user.Id));
        Assert.Equal(["Manager"], store.RolesOf(id, db, transaction));
        using (var other = fx.Open())
        {
            Assert.Equal([committed.Id], store.UsersWithRole("Manager", other).Select(user => user.Id));
            Assert.Empty(store.RolesOf(id, other));
        }
        transaction.Rollback();
        Assert.Equal([committed.Id], store.UsersWithRole("Manager", db).Select(user => user.Id));
    }

    [PostgresFact]
    public void Upsert_alone_leaves_the_stored_roles_unchanged()
    {
        using var fx = New();
        var store = new PlatformUserStore(fx.Provider);
        var user = store.SignIn("dev:a", "A", null, ["Manager", "Sales"]);
        var again = store.Upsert("dev:a", "A renamed", "a@example.test");
        Assert.Equal(user.Id, again.Id);
        using var db = fx.Open();
        Assert.Equal(["Manager", "Sales"], store.RolesOf(user.Id, db));
        var fresh = store.Upsert("dev:b", "B", null);
        Assert.Empty(store.RolesOf(fresh.Id, db));
    }

    [PostgresFact]
    public void The_role_table_is_only_written_through_the_platform_sql_statements()
    {
        using var fx = New();
        Assert.Throws<ArgumentException>(() => fx.Provider.PlatformSql.Insert(new PlatformInsert(PlatformTable.UserRole,
            new Dictionary<string, object?> { ["user_id"] = 1L, ["role"] = "Manager" })));
        Assert.Throws<ArgumentException>(() => fx.Provider.PlatformSql.RenameRegistry(PlatformTable.UserRole, 1, "x"));
        Assert.Equal(["user_id", "role"], PlatformSchema.ColumnsFor(PlatformTable.UserRole).Select(PlatformSchema.ColumnName));
        var sql = fx.Provider.QueryCompiler.Compile(new PlatformQuery(PlatformTable.UserRole, [PlatformColumn.UserId], PlatformColumn.Role, "Manager"));
        Assert.DoesNotContain("Manager", sql.Sql);
        Assert.Equal("Manager", sql.Parameters.Values.Single());
    }
}
