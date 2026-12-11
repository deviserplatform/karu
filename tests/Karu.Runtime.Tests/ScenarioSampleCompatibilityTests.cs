using System.Net.Http.Json;
using System.Text.Json;

namespace Karu.Runtime.Tests;

public sealed class ScenarioSampleCompatibilityTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task One_and_two_step_sample_copies_preserve_publication_and_rejection_on_sqlite(bool two) => Run(false, two);

    [PostgresFact]
    public async Task One_and_two_step_sample_copies_preserve_publication_and_rejection_on_postgresql()
    {
        await Run(true, false);
        await Run(true, true);
    }

    [Fact]
    public async Task Two_step_oidc_and_escalation_keep_distinct_actors_on_sqlite()
    {
        await SampleOidcApiTests.ProviderManagerApproves(false, true);
        await SampleEscalationCases.OverdueApproval(false, true);
    }

    [PostgresFact]
    public async Task Two_step_oidc_and_escalation_keep_distinct_actors_on_postgresql()
    {
        await SampleOidcApiTests.ProviderManagerApproves(true, true);
        await SampleEscalationCases.OverdueApproval(true, true);
    }

    internal static void Steps(string root, bool two)
    {
        var path = Path.Combine(root, "features/catalogue/catalogue.app.yaml");
        var yaml = File.ReadAllText(path).Replace("      - name: FinanceReview\n        approvers: { role: Finance }\n        rule: any\n", "");
        if (two) yaml = yaml.Replace("    onApproved: PublishProduct", "      - name: FinanceReview\n        approvers: { role: Finance }\n        rule: any\n    onApproved: PublishProduct")
            .Replace("read: [Sales, Warehouse, Support, Manager, Admin]", "read: [Sales, Warehouse, Support, Manager, Admin, Finance]");
        File.WriteAllText(path, yaml);
    }

    private static async Task Run(bool postgres, bool two)
    {
        using var h = await SampleCustomerHarness.Start(postgres, prepare: root => Steps(root, two));
        using var manager = await h.Client("manager.dev");
        var refs = await SampleApi.Refs(manager);
        var published = await SampleApi.CreateProduct(manager, refs, "COMP-P", "Publication");
        var result = await SampleApprovalSupport.Publish(manager, published, "Publish reviewed");
        Assert.Equal(1, h.Count($"SELECT count(*) FROM karu_audit_entry a JOIN karu_entity_type e ON e.id = a.entity_type_id JOIN karu_user u ON u.id = a.actor_id WHERE e.qualified_name = 'Catalogue.Product' AND a.record_key = '{published}' AND a.action = 'Created' AND a.actor_kind = 'User' AND u.subject = 'dev:manager.dev'"));
        Assert.Equal(two ? "dev:finance.dev" : "dev:manager.dev", result.DecidingSubject);
        Assert.Equal(two ? 2 : 1, h.Count($"SELECT count(*) FROM karu_approval_audit WHERE request_id = {result.RequestId} AND action = 'Decided'"));
        Assert.Equal(1, h.Count($"SELECT count(*) FROM karu_approval_audit a JOIN karu_user u ON u.id = a.actor_id WHERE a.request_id = {result.RequestId} AND a.action = 'CommandExecuted' AND a.actor_kind = 'System' AND u.subject = '{result.DecidingSubject}'"));
        // The restored Manager still owns subsequent commands and their same-transaction subscriber writes.
        var repriced = await manager.PostAsJsonAsync($"/api/command/catalogue/RepriceProduct/{published}", new { percent = 10 });
        Assert.Equal(System.Net.HttpStatusCode.OK, repriced.StatusCode);
        Assert.Equal(1, h.Count($"SELECT count(*) FROM catalogue_price_change WHERE product_id = {published} AND price = 110 AND deleted_at IS NULL"));
        Assert.Equal(1, h.Count($"SELECT count(*) FROM karu_audit_entry a JOIN karu_entity_type e ON e.id = a.entity_type_id JOIN karu_user u ON u.id = a.actor_id WHERE e.qualified_name = 'Catalogue.PriceChange' AND a.action = 'Created' AND a.actor_kind = 'User' AND u.subject = 'dev:manager.dev' AND a.cause_entry_id IS NOT NULL"));
        // Publication restores the manager: creation remains authorized without another sign-in.
        var rejected = await SampleApi.CreateProduct(manager, refs, "COMP-R", "Rejection");
        if (two)
        {
            await SampleApprovalSupport.ProvisionFinance(manager, rejected);
            var intermediate = await SampleApprovalSupport.DecideStep(manager, rejected, "ManagerReview", "dev:manager.dev");
            Assert.Equal("Pending", intermediate.Reply.GetProperty("status").GetString());
            Assert.Equal("Draft", (await manager.GetFromJsonAsync<JsonElement>($"/api/data/catalogue/Product/{rejected}")).GetProperty("status").GetString());
            using var finance = await h.Client("finance.dev");
            var refusal = await SampleApprovalSupport.DecideStep(finance, rejected, "FinanceReview", "dev:finance.dev", "Rejected", "Budget refused");
            Assert.Equal("Rejected", refusal.Reply.GetProperty("status").GetString());
            Assert.Equal(1, h.Count($"SELECT count(*) FROM karu_approval_audit WHERE request_id = {refusal.RequestId} AND action = 'Decided' AND comment = 'Budget refused'"));
        }
        else await TestSupport.Decide(manager, rejected, "Rejected", "Budget refused");
        Assert.Equal("Draft", (await manager.GetFromJsonAsync<JsonElement>($"/api/data/catalogue/Product/{rejected}")).GetProperty("status").GetString());
        if (two)
        {
            var managerRejected = await SampleApi.CreateProduct(manager, refs, "COMP-M", "Manager rejection");
            await TestSupport.Decide(manager, managerRejected, "Rejected", "Manager refused");
            var history = await SampleApprovalSupport.Json(await manager.GetAsync($"/api/approvals/record/catalogue/Product/{managerRejected}"));
            var run = Assert.Single(history.GetProperty("items").EnumerateArray());
            Assert.Equal("Rejected", run.GetProperty("status").GetString());
            Assert.Equal("Cancelled", run.GetProperty("steps")[1].GetProperty("status").GetString());
            Assert.Equal("Manager refused", run.GetProperty("steps")[0].GetProperty("assignments").EnumerateArray()
                .Single(a => a.GetProperty("status").GetString() == "Rejected").GetProperty("comment").GetString());
            Assert.Equal("Draft", (await manager.GetFromJsonAsync<JsonElement>($"/api/data/catalogue/Product/{managerRejected}")).GetProperty("status").GetString());
        }
        using var sales = await h.Client("sales.dev");
        var visible = (await sales.GetFromJsonAsync<JsonElement>("/api/data/catalogue/Product?size=100")).GetProperty("items").EnumerateArray().ToArray();
        Assert.Contains(visible, p => p.GetProperty("id").GetInt64() == published);
        Assert.DoesNotContain(visible, p => p.GetProperty("id").GetInt64() == rejected);
    }
}
