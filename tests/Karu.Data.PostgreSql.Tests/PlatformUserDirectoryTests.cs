using System.Data.Common;
using Karu.Data.Platform;
using Xunit;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>add-oidc-sign-in 5.1: the stored-role directory, its transactional overloads and the default overloads.</summary>
public sealed class PlatformUserDirectoryTests
{
    [Fact]
    public void Find_returns_null_for_an_unknown_subject_and_the_stored_roles_for_a_known_one()
    {
        using var h = new StoredRoleFixture();
        h.SignIn("zed", "Sales", "Manager", "Auditor");
        Assert.Null(h.Directory.Find("dev:nobody"));
        var found = h.Directory.Find("dev:zed")!;
        Assert.Equal("dev:zed", found.Subject);
        Assert.Equal("zed", found.DisplayName);
        Assert.Equal(["Auditor", "Manager", "Sales"], found.Roles); // ordinal order
        h.SignIn("zed", "Reader"); // the next sign-in replaces the roles
        Assert.Equal(["Reader"], h.Directory.Find("dev:zed")!.Roles);
        h.SignIn("zed");
        Assert.Empty(h.Directory.Find("dev:zed")!.Roles); // a user row alone is enough to be found
        using var c = h.Open(); using var t = c.BeginTransaction();
        Assert.Null(h.Directory.Find("dev:nobody", c, t));
        Assert.Equal("dev:zed", h.Directory.Find("dev:zed", c, t)!.Subject);
    }

    [Fact]
    public void ForRole_lists_signed_in_holders_by_user_id_and_matches_the_role_case_sensitively()
    {
        using var h = new StoredRoleFixture();
        h.SignIn("b", "Manager"); h.SignIn("a", "Manager", "Sales"); h.SignIn("c", "manager");
        Assert.Equal(["dev:b", "dev:a"], h.Directory.ForRole("Manager").Select(i => i.Subject)); // user id order, not name order
        Assert.Equal(["dev:c"], h.Directory.ForRole("manager").Select(i => i.Subject));
        Assert.Equal(["Manager", "Sales"], h.Directory.ForRole("Sales").Single().Roles);
        Assert.Empty(h.Directory.ForRole("Admin"));
        Assert.True(h.Directory.HasRole("dev:a", "Sales"));
        Assert.False(h.Directory.HasRole("dev:b", "Sales"));
        Assert.False(h.Directory.HasRole("dev:ghost", "Sales"));
    }

    [Fact]
    public void The_transactional_overloads_read_the_callers_transaction()
    {
        using var h = new StoredRoleFixture();
        var user = h.SignIn("zed", "Reader");
        using (var c = h.Open())
        {
            using var t = c.BeginTransaction();
            var insert = h.Provider.PlatformSql.InsertUserRole(user.Id, "Sales");
            Dapper.SqlMapper.Execute(c, insert.Sql, insert.Parameters, t);
            Assert.Equal(["dev:zed"], h.Directory.ForRole("Sales", c, t).Select(i => i.Subject)); // uncommitted, same transaction
            Assert.Equal(["Reader", "Sales"], h.Directory.Find("dev:zed", c, t)!.Roles);
            t.Rollback();
        }
        Assert.Empty(h.Directory.ForRole("Sales"));
        Assert.Equal(["Reader"], h.Directory.Find("dev:zed")!.Roles);
    }

    private sealed class InMemory : IApproverDirectory
    {
        public List<string> Calls { get; } = [];
        private readonly ApproverIdentity _user = new("dev:mem", "mem", ["Manager"]);
        public ApproverIdentity? Find(string subject) { Calls.Add("Find " + subject); return subject == _user.Subject ? _user : null; }
        public IReadOnlyList<ApproverIdentity> ForRole(string role) { Calls.Add("ForRole " + role); return role == "Manager" ? [_user] : []; }
        public bool HasRole(string subject, string role) => Find(subject)?.Roles.Contains(role) == true;
    }

    [Fact]
    public void The_default_overloads_delegate_to_the_connection_less_methods_of_an_in_memory_directory()
    {
        using var h = new StoredRoleFixture();
        IApproverDirectory directory = new InMemory();
        using var c = h.Open(); using var t = c.BeginTransaction();
        Assert.Equal("mem", directory.Find("dev:mem", c, t)!.DisplayName);
        Assert.Null(directory.Find("dev:other", c, null));
        Assert.Equal(["dev:mem"], directory.ForRole("Manager", c, t).Select(i => i.Subject));
        Assert.Empty(directory.ForRole("Sales", c, null));
        Assert.Equal(["Find dev:mem", "Find dev:other", "ForRole Manager", "ForRole Sales"], ((InMemory)directory).Calls);
    }

    private sealed class Recording(IApproverDirectory inner) : IApproverDirectory
    {
        public List<(DbConnection? Connection, DbTransaction? Transaction)> Seen { get; } = [];
        public int Plain { get; private set; }
        public ApproverIdentity? Find(string subject) { Plain++; return inner.Find(subject); }
        public IReadOnlyList<ApproverIdentity> ForRole(string role) { Plain++; return inner.ForRole(role); }
        public bool HasRole(string subject, string role) => inner.HasRole(subject, role);
        public IReadOnlyList<ApproverIdentity> ForRole(string role, DbConnection connection, DbTransaction? transaction)
        {
            Seen.Add((connection, transaction));
            return inner.ForRole(role, connection, transaction);
        }
    }

    [Fact]
    public void Store_ForRole_uses_only_the_transactional_overload_with_the_callers_connection_and_transaction()
    {
        using var h = new StoredRoleFixture();
        var signed = h.SignIn("zed", "Sales");
        var recording = new Recording(h.Directory);
        using var c = h.Open(); using var t = c.BeginTransaction();
        var users = h.Users.ForRole("Sales", recording, c, t);
        Assert.Equal([signed.Id], users.Select(u => u.Id));
        Assert.Equal(0, recording.Plain);
        var seen = Assert.Single(recording.Seen);
        Assert.Same(c, seen.Connection);
        Assert.Same(t, seen.Transaction);
        Assert.Empty(h.Users.ForRole("Auditor", recording, c, t));
    }
}
