using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Karu.Runtime.Tests;

/// <summary>Sample publication setup with explicit actors; TestSupport.Decide still decides just one assignment.</summary>
internal static class SampleApprovalSupport
{
    internal sealed record Publication(long RequestId, string DecidingSubject, string DecisionPath, JsonElement Reply);

    internal static async Task<bool> HasFinance(HttpClient manager, long product)
    {
        var body = await Json(await manager.GetAsync($"/api/approvals/record/catalogue/Product/{product}"));
        var request = Assert.Single(body.GetProperty("items").EnumerateArray());
        var names = request.GetProperty("steps").EnumerateArray().Select(s => s.GetProperty("stepName").GetString()).ToArray();
        Assert.True(names.SequenceEqual(new[] { "ManagerReview" }) || names.SequenceEqual(new[] { "ManagerReview", "FinanceReview" }));
        return names.Length == 2;
    }

    internal static async Task<bool> ProvisionFinance(HttpClient manager, long product)
    {
        var finance = await HasFinance(manager, product);
        if (finance)
        {
            try { await TestSupport.SignIn(manager, "finance.dev"); }
            finally { await TestSupport.SignIn(manager); }
        }
        return finance;
    }

    internal static async Task<Publication> DecideStep(HttpClient client, long product, string step, string subject,
        string decision = "Approved", string comment = "")
    {
        var pending = await Json(await client.GetAsync("/api/approvals/pending?size=100"));
        var item = Assert.Single(pending.GetProperty("items").EnumerateArray(), i =>
            i.GetProperty("entity").GetString() == "Catalogue.Product" && i.GetProperty("recordId").GetInt64() == product);
        Assert.Equal(step, item.GetProperty("stepName").GetString());
        var path = $"/api/approvals/{item.GetProperty("assignmentId").GetInt64()}/decision";
        return new(item.GetProperty("requestId").GetInt64(), subject, path,
            await Json(await client.PostAsJsonAsync(path, new { decision, comment })));
    }

    internal static async Task<Publication> Publish(HttpClient manager, long product, string comment = "")
    {
        var finance = await ProvisionFinance(manager, product);
        var result = await DecideStep(manager, product, "ManagerReview", "dev:manager.dev", comment: comment);
        if (finance)
        {
            Assert.Equal("Pending", result.Reply.GetProperty("status").GetString());
            Assert.Equal("Draft", (await Json(await manager.GetAsync($"/api/data/catalogue/Product/{product}"))).GetProperty("status").GetString());
            try
            {
                await TestSupport.SignIn(manager, "finance.dev");
                result = await DecideStep(manager, product, "FinanceReview", "dev:finance.dev", comment: comment);
            }
            finally { await TestSupport.SignIn(manager); }
        }
        Assert.Equal("Approved", result.Reply.GetProperty("status").GetString());
        Assert.Equal("Active", (await Json(await manager.GetAsync($"/api/data/catalogue/Product/{product}"))).GetProperty("status").GetString());
        return result;
    }

    internal static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync();
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{response.RequestMessage?.RequestUri}: {(int)response.StatusCode} {text}");
            return JsonDocument.Parse(text).RootElement.Clone();
        }
    }
}
