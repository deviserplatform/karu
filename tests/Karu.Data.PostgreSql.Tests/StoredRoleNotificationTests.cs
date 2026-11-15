using Xunit;

namespace Karu.Data.PostgreSql.Tests;

[Collection("Approval writer gate")]
/// <summary>add-oidc-sign-in 5.3: <c>role</c> recipients are the persisted users whose stored roles include the role.</summary>
public sealed class StoredRoleNotificationTests
{
    [Fact]
    public void Role_member_who_never_signed_in_gets_nothing_and_the_write_succeeds()
    {
        using var h = new StoredRoleFixture();
        h.SignIn("manager1", "Manager", "Reader");
        h.SignIn("sales1", "Sales");                                        // sales2 is configured but has never signed in
        var request = h.Start();
        Assert.Equal("Pending", h.Request(request).Status);
        var sales = h.Notifications().Where(n => n.Definition == "RequestedSales").ToArray();
        Assert.Equal("sales1", Assert.Single(sales).Recipient);
        Assert.Equal("Lamp awaits approval (sales)", sales[0].Text);
        Assert.DoesNotContain(h.Notifications(), n => n.Recipient == "sales2");
    }

    [Fact]
    public void Nobody_to_tell_no_notification_row_is_written_and_the_write_succeeds()
    {
        using var h = new StoredRoleFixture();
        h.SignIn("manager1", "Manager", "Reader");
        var request = h.Start();
        Assert.Equal("Pending", h.Request(request).Status);
        Assert.DoesNotContain(h.Notifications(), n => n.Definition is "RequestedAuditors" or "RequestedSales");
        Assert.Equal(["manager1"], h.Notifications().Select(n => n.Recipient));  // only the Manager rule found anybody
    }

    [Fact]
    public void Role_stored_at_sign_in_not_configured_the_user_is_told_only_after_signing_in_with_the_role()
    {
        using var h = new StoredRoleFixture();
        h.SignIn("boss", "Manager", "Reader");
        h.SignIn("manager1", "Sales");                                      // the identity file now gives it Manager too, the store does not yet
        h.Start(1);
        var managers = h.Notifications().Where(n => n.Definition == "RequestedManagers").Select(n => n.Recipient).ToArray();
        Assert.Equal(["boss"], managers);
        h.SignIn("manager1", "Manager", "Sales");
        h.Start(2);
        Assert.Equal(["boss", "boss", "manager1"], h.Notifications().Where(n => n.Definition == "RequestedManagers").Select(n => n.Recipient).Order());
    }

    [Fact]
    public void Escalation_approvers_only_the_added_user_is_told()
    {
        using var h = new StoredRoleFixture();
        h.SignIn("manager1", "Manager", "Reader");
        h.SignIn("admin", "Admin", "Manager", "Reader");
        var request = h.Start();
        var before = h.Notifications().Count;
        h.SignIn("owner", "Admin", "Reader");
        h.Clock.Advance(TimeSpan.FromDays(3));
        Assert.Equal(1, h.Escalation.EscalateDue().Escalated);
        var overdue = h.Notifications().Skip(before).Where(n => n.Definition == "Overdue").ToArray();
        Assert.Equal("owner", Assert.Single(overdue).Recipient);
        Assert.Equal("Lamp is overdue for approval", overdue[0].Text);
        Assert.Equal("Pending", h.Request(request).Status);
    }
}
