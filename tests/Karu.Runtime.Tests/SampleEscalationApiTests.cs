using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Karu.Data.Jobs;
using Karu.Runtime.Jobs;

namespace Karu.Runtime.Tests;

/// <summary>add-jobs-and-escalation group 15.1 on the real sample, on SQLite and PostgreSQL, with a test clock: approvals "Overdue
/// product approval on the sample" and notifications "Escalation approvers".</summary>
public sealed class SampleEscalationApiTests
{
    [Fact] public Task Overdue_product_approval_escalates_to_owner_dev_who_approves_it_on_sqlite() => SampleEscalationCases.OverdueApproval(false);
    [PostgresFact] public Task Overdue_product_approval_escalates_to_owner_dev_who_approves_it_on_postgresql() => SampleEscalationCases.OverdueApproval(true);
}

internal static class SampleEscalationCases
{
    private static async Task<JsonElement[]> Items(HttpClient client, string url) => (await SampleJobHost.Get(client, url)).GetProperty("items").EnumerateArray().ToArray();

    public static async Task OverdueApproval(bool postgres, bool? twoSteps = null)
    {
        using var h = new SampleJobHost(postgres);
        if (twoSteps is { } two) ScenarioSampleCompatibilityTests.Steps(h.Model, two);
        await h.Start();
        // Escalation only adds users who have signed in once.
        using var manager = await h.SignedIn("manager.dev");
        using var admin = await h.SignedIn("admin.dev");
        using var owner = await h.SignedIn("owner.dev");
        var refs = await SampleApi.Refs(manager);
        var product = await SampleApi.CreateProduct(manager, refs, "ES-1", "Lamp");

        var finance = await SampleApprovalSupport.ProvisionFinance(manager, product);

        // Before the due time owner.dev has nothing to decide and is not an approver of the step.
        Assert.Empty(await Items(owner, "/api/approvals/pending"));
        h.Clock.Advance(TimeSpan.FromDays(2) + TimeSpan.FromMinutes(1));
        var outcome = await h.Trigger(SampleJobHost.Escalation);

        Assert.True(outcome.State == JobRunState.Succeeded, outcome.Summary);
        Assert.True(outcome.Recorded);
        Assert.Equal(JobRunStore.Succeeded, Assert.Single(h.Store.Runs(SampleJobHost.Escalation)).Status);
        Assert.Equal(1, h.Count("SELECT count(*) FROM karu_approval_audit WHERE action = 'Escalated'"));

        // Escalation adds owner.dev (Admin only) next to the original Manager assignees manager.dev and admin.dev.
        var pending = Assert.Single(await Items(owner, "/api/approvals/pending"));
        Assert.Equal(product, pending.GetProperty("recordId").GetInt64());
        Assert.Equal("ManagerReview", pending.GetProperty("stepName").GetString());
        Assert.Single(await Items(manager, "/api/approvals/pending"));
        Assert.Single(await Items(admin, "/api/approvals/pending"));

        // "Escalation approvers": only owner.dev gets the overdue notification.
        var overdue = Assert.Single(await Items(owner, "/api/notifications"));
        Assert.Equal("Product ES-1 (Lamp) is overdue for approval", overdue.GetProperty("message").GetProperty("text").GetString());
        Assert.Equal("catalogue.notifications.productApprovalOverdue", overdue.GetProperty("message").GetProperty("key").GetString());
        foreach (var other in new[] { manager, admin })
            Assert.DoesNotContain("overdue", string.Join("|", (await Items(other, "/api/notifications")).Select(n => n.GetProperty("message").GetProperty("text").GetString())));

        // owner.dev approves the escalated Manager step; its other assignments are cancelled.
        // A declared Finance review remains pending until Finance decides.
        using (var decision = await owner.PostAsJsonAsync($"/api/approvals/{pending.GetProperty("assignmentId").GetInt64()}/decision", new { decision = "Approved", comment = "overdue, approved" }))
            Assert.True(decision.StatusCode == HttpStatusCode.OK, await decision.Content.ReadAsStringAsync());
        if (finance)
        {
            Assert.Equal("Draft", (await SampleJobHost.Get(manager, $"/api/data/catalogue/Product/{product}")).GetProperty("status").GetString());
            using var financeClient = await h.SignedIn("finance.dev");
            await SampleApprovalSupport.DecideStep(financeClient, product, "FinanceReview", "dev:finance.dev");
        }
        Assert.Equal("Active", (await SampleJobHost.Get(manager, $"/api/data/catalogue/Product/{product}")).GetProperty("status").GetString());
        Assert.Empty(await Items(owner, "/api/approvals/pending"));
        Assert.Empty(await Items(manager, "/api/approvals/pending"));
        Assert.Empty(await Items(admin, "/api/approvals/pending"));
        Assert.Equal(1, h.Count("SELECT count(*) FROM karu_approval_audit WHERE action = 'Escalated'"));
    }
}
