using Karu.Data.Approvals;
using Karu.Data.Platform;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using Xunit;

namespace Karu.Data.PostgreSql.Tests;

[Collection("Approval writer gate")]
/// <summary>add-oidc-sign-in 5.2 and 5.4: approvals decide eligibility from the roles stored at the latest sign-in.</summary>
public sealed class StoredRoleApprovalTests
{
    [Fact]
    public void Unsigned_in_and_newly_signed_in_users_are_assigned_only_at_the_activation_of_a_later_step()
    {
        using var h = new StoredRoleFixture("two");
        var first = h.SignIn("manager1", "Manager", "Reader");
        var request = h.Start();                       // manager2 is a configured Manager who has not signed in yet
        var step1 = h.Steps(request)[0];
        Assert.Equal([first.Id], h.Assignments(step1.Id).Select(a => a.ApproverId));
        var second = h.SignIn("manager2", "Manager", "Reader");
        Assert.Equal([first.Id], h.Assignments(step1.Id).Select(a => a.ApproverId)); // a later sign-in never changes a snapshot
        Assert.Equal(ApprovalDecisionStatus.Pending, h.Decisions.Decide(h.AssignmentOf(step1.Id, first).Id, "Approved", "ok", h.CallerFor("manager1")).Status);
        var step2 = h.Steps(request)[1];
        Assert.Equal([first.Id, second.Id], h.Assignments(step2.Id).Select(a => a.ApproverId).Order());
    }

    [Fact]
    public void Role_revoked_the_pending_list_omits_the_assignment_and_the_decision_is_forbidden_without_changes()
    {
        using var h = new StoredRoleFixture();
        var manager = h.SignIn("manager1", "Manager", "Reader");
        var request = h.Start();
        var assignment = h.AssignmentOf(h.Steps(request).Single().Id, manager);
        Assert.Equal(assignment.Id, Assert.Single(h.Pending.List(h.CallerFor("manager1")).Items).AssignmentId);
        h.SignIn("manager1", "Reader"); // signs in again without Manager
        Assert.Empty(h.Pending.List(h.CallerFor("manager1")).Items);
        Assert.Equal(0, h.Pending.List(h.CallerFor("manager1")).Total);
        Assert.Equal(ApprovalDecisionError.Forbidden, Assert.Throws<ApprovalDecisionException>(() =>
            h.Decisions.Authorize(assignment.Id, h.CallerFor("manager1"))).Error);
        Assert.Equal(ApprovalDecisionError.Forbidden, Assert.Throws<ApprovalDecisionException>(() =>
            h.Decisions.Decide(assignment.Id, "Approved", "late", h.CallerFor("manager1"))).Error);
        Assert.Equal("Pending", h.Request(request).Status);
        Assert.Equal("Pending", h.Assignments(h.Steps(request).Single().Id).Single().Status);
        Assert.Equal("Draft", h.ProductStatus());
    }

    [Fact]
    public void CanDecide_is_false_after_the_role_is_revoked_and_true_again_when_it_is_stored_again()
    {
        using var h = new StoredRoleFixture();
        var manager = h.SignIn("manager1", "Manager", "Reader");
        var request = h.Start();
        var assignment = h.AssignmentOf(h.Steps(request).Single().Id, manager);
        bool CanDecide() => h.Records.For(h.CallerFor("manager1"), h.Product, 1)!.Items.Single().Steps.Single().Assignments
            .Single(a => a.AssignmentId == assignment.Id).CanDecide;
        Assert.True(CanDecide());
        h.SignIn("manager1", "Reader");
        Assert.False(CanDecide());
        h.SignIn("manager1", "Manager", "Reader");
        Assert.True(CanDecide());
    }

    [Fact]
    public void A_user_who_never_signed_in_has_no_identity_for_pending_records_or_decisions()
    {
        using var h = new StoredRoleFixture();
        var manager = h.SignIn("manager1", "Manager", "Reader");
        var request = h.Start();
        var assignment = h.AssignmentOf(h.Steps(request).Single().Id, manager);
        var ghost = h.CallerFor("ghost");
        Assert.Equal(ApprovalDecisionError.Unauthenticated, Assert.Throws<ApprovalDecisionException>(() => h.Pending.List(ghost)).Error);
        Assert.Equal(ApprovalDecisionError.Unauthenticated, Assert.Throws<ApprovalDecisionException>(() => h.Decisions.Decide(assignment.Id, "Approved", "x", ghost)).Error);
    }

    [Fact]
    public void A_resolver_subject_is_accepted_only_when_its_user_row_exists()
    {
        using var h = new StoredRoleFixture("resolver");
        h.ResolverSubjects.Add("dev:picked");
        Assert.Throws<ExtensionFailedException>(() => h.Start());          // no karu_user row for dev:picked
        Assert.Equal(0, h.Requests());                                     // the whole write rolled back
        var picked = h.SignIn("picked", "Reader");                         // no Manager role is needed for a resolver step
        var request = h.Start();
        var assignment = h.AssignmentOf(h.Steps(request).Single().Id, picked);
        Assert.Equal(assignment.Id, Assert.Single(h.Pending.List(h.CallerFor("picked")).Items).AssignmentId);
        Assert.Equal(ApprovalDecisionStatus.Approved, h.Decisions.Decide(assignment.Id, "Approved", "ok", h.CallerFor("picked")).Status);
    }

    [Fact]
    public void A_caller_with_Subject_resolves_its_actor_by_subject_even_when_its_name_differs()
    {
        using var h = new StoredRoleFixture();
        var alice = h.Users.SignIn("oidc|alice", "Alice Example", null, ["Manager", "Reader"]);
        var viaSubject = new Caller("Alice E.", new HashSet<string>(["Reader"])) { Subject = "oidc|alice" };
        using (var c = h.Open())
        {
            using var t = c.BeginTransaction();
            Assert.Equal(alice.Id, h.Runtime.Scope(c, t, viaSubject, new SavePipeline(h.Provider, h.Model)).InitiatingActor!.Id);
        }
        var request = h.Start(1, viaSubject);                              // activation also names the requester by subject
        Assert.Equal(alice.Id, h.Request(request).RequestedBy);
        var assignment = h.AssignmentOf(h.Steps(request).Single().Id, alice);
        Assert.Equal(assignment.Id, Assert.Single(h.Pending.List(viaSubject).Items).AssignmentId);
        Assert.Equal(ApprovalDecisionStatus.Approved, h.Decisions.Decide(assignment.Id, "Approved", "ok", viaSubject).Status);
    }

    [Fact]
    public void A_caller_without_Subject_still_resolves_through_subjectForName()
    {
        using var h = new StoredRoleFixture();
        var bob = h.SignIn("bob", "Reader");
        using var c = h.Open(); using var t = c.BeginTransaction();
        SaveScope Scope(Caller caller) => h.Runtime.Scope(c, t, caller, new SavePipeline(h.Provider, h.Model));
        Assert.Equal(bob.Id, Scope(h.CallerFor("bob")).InitiatingActor!.Id);
        Assert.Null(Scope(h.CallerFor("nobody")).InitiatingActor);          // dev:nobody never signed in
        // The subject wins over the name: a name that maps to another signed-in user does not matter.
        var other = new Caller("bob", new HashSet<string>(["Reader"])) { Subject = "dev:Requester" };
        Assert.Equal(h.Users.Find("dev:Requester")!.Id, Scope(other).InitiatingActor!.Id);
        Assert.Null(Scope(new Caller("bob", new HashSet<string>(["Reader"])) { Subject = "oidc|unknown" }).InitiatingActor);
        Assert.Null(Scope(Caller.Unrestricted).InitiatingActor);
    }
}
