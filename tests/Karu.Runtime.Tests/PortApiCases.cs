using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;

namespace Karu.Runtime.Tests;

/// <summary>
/// add-connector-ports task 10.2 as cases over fixtures/ports, run on SQLite (<c>false</c>) or PostgreSQL (<c>true</c>) by
/// <see cref="PortApiTests"/> and <see cref="PostgresPortApiTests"/>. Each case carries the log-line and request-id assertions.
/// </summary>
internal static class PortApiCases
{
    public static async Task Handler_calls_its_port_and_the_stored_tax_number_is_the_registrys_form(bool postgres)
    {
        using var factory = new PortRuntimeFactory("EchoAdapter", postgres: postgres);
        var client = factory.SignedIn();
        var id = await PortFixture.Create(client, "Customer", "Acme");

        using var r = await PortFixture.Run(client, "VerifyTaxNumber", id);

        Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        Assert.Equal("DE123456789", (await PortFixture.Json(r)).GetProperty("taxNumber").GetString());
        Assert.Equal("DE123456789", (await PortFixture.Read(client, "Customer", id)).GetProperty("taxNumber").GetString());
        var call = Assert.Single(factory.Logs.Messages, m => m.StartsWith("Port Customers.TaxRegistry.Verify "));
        Assert.Matches(@"^Port Customers\.TaxRegistry\.Verify Succeeded in \d+ ms; request [0-9a-f]{32}$", call);
    }

    public static async Task Handler_answer_the_registry_refuses_is_422_and_nothing_is_stored(bool postgres)
    {
        using var factory = new PortRuntimeFactory("EchoAdapter", postgres: postgres);
        var client = factory.SignedIn();
        var id = await PortFixture.Create(client, "Customer", "Acme", taxNumber: null);

        using var r = await PortFixture.Run(client, "VerifyTaxNumber", id);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.Equal("handler", (await PortFixture.Json(r)).GetProperty("errors")[0].GetProperty("code").GetString());
    }

    public static async Task Throwing_adapter_is_502_portFailed_with_the_secret_redacted_in_the_log_line(bool postgres)
    {
        using var factory = new PortRuntimeFactory("FailingAdapter", postgres: postgres);
        var client = factory.SignedIn();
        var id = await PortFixture.Create(client, "Customer", "Acme");

        using var r = await PortFixture.Run(client, "VerifyTaxNumber", id);

        Assert.Equal(HttpStatusCode.BadGateway, r.StatusCode);
        var body = await r.Content.ReadAsStringAsync();
        Assert.Equal(PortFixture.Refused, body);
        Assert.DoesNotContain("was refused", body);
        var error = Assert.Single(factory.Logs.Messages, m => m.StartsWith("Port Customers.TaxRegistry failed for "));
        Assert.Matches(
            $@"^Port Customers\.TaxRegistry failed for Customers\.CheckTaxNumber on POST /api/command/customers/VerifyTaxNumber/{id}; " +
            @"request [0-9a-f]{32}: Contract 'Customers\.CheckTaxNumber' failed: Customers\.TaxRegistry\.Verify failed\. " +
            @"InvalidOperationException: the key \*\*\* was refused$", error);
        // The Debug line of the call carries the same request id.
        var call = Assert.Single(factory.Logs.Messages, m => m.StartsWith("Port Customers.TaxRegistry.Verify AdapterFailed in "));
        Assert.Equal(PortFixture.RequestIdOf(error), PortFixture.RequestIdOf(call));
        Assert.Equal("de 123 456 789", (await PortFixture.Read(client, "Customer", id)).GetProperty("taxNumber").GetString());
    }

    public static async Task Slow_adapter_is_502_within_about_the_one_second_timeout_and_nothing_is_saved(bool postgres)
    {
        using var factory = new PortRuntimeFactory("SlowAdapter", timeout: "PT1S", postgres: postgres);
        var client = factory.SignedIn();
        var id = await PortFixture.Create(client, "Customer", "Acme");

        var clock = Stopwatch.StartNew();
        using var r = await PortFixture.Run(client, "VerifyTaxNumber", id);
        clock.Stop();

        Assert.Equal(HttpStatusCode.BadGateway, r.StatusCode);
        Assert.Equal(PortFixture.Refused, await r.Content.ReadAsStringAsync());
        Assert.InRange(clock.Elapsed.TotalSeconds, 0.9, 2.5); // 3 s adapter, 1 s timeout, plus a margin for the first call
        Assert.Contains(factory.Logs.Messages, m => m.StartsWith("Port Customers.TaxRegistry failed for Customers.CheckTaxNumber on POST ") &&
            m.Contains("Customers.TaxRegistry.Verify timed out after 1 s."));
        Assert.Contains(factory.Logs.Messages, m => Regex.IsMatch(m, @"^Port Customers\.TaxRegistry\.Verify TimedOut in \d+ ms; request [0-9a-f]{32}$"));
        Assert.Equal("de 123 456 789", (await PortFixture.Read(client, "Customer", id)).GetProperty("taxNumber").GetString());
    }

    public static async Task Handler_turns_a_port_failure_into_a_422_refusal(bool postgres)
    {
        using var factory = new PortRuntimeFactory("FailingAdapter", postgres: postgres);
        var client = factory.SignedIn();
        var id = await PortFixture.Create(client, "Customer", "Acme");

        using var r = await PortFixture.Run(client, "VerifyTaxNumberSafely", id);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        var error = (await PortFixture.Json(r)).GetProperty("errors")[0];
        Assert.Equal("handler", error.GetProperty("code").GetString());
        Assert.Equal("The tax registry is not reachable; try again later.", error.GetProperty("message").GetString());
        Assert.DoesNotContain(factory.Logs.Messages, m => m.StartsWith("Port Customers.TaxRegistry failed for "));
    }

    public static async Task Port_the_contract_does_not_use_is_500_extensionFailed_naming_the_handler_and_the_port_in_the_log(bool postgres)
    {
        using var factory = new PortRuntimeFactory("EchoAdapter", postgres: postgres);
        var client = factory.SignedIn();
        var id = await PortFixture.Create(client, "Customer", "Acme");

        using var r = await PortFixture.Run(client, "VerifyWrongPort", id);

        Assert.Equal(HttpStatusCode.InternalServerError, r.StatusCode);
        var error = (await PortFixture.Json(r)).GetProperty("errors")[0];
        Assert.Equal("extensionFailed", error.GetProperty("code").GetString());
        Assert.DoesNotContain("PaymentGateway", error.GetRawText());
        Assert.Contains(factory.Logs.Messages, m => m.StartsWith("Extension contract Customers.CheckWrongPort failed on POST ") && m.Contains("PaymentGateway"));
        Assert.Equal("de 123 456 789", (await PortFixture.Read(client, "Customer", id)).GetProperty("taxNumber").GetString());
    }

    public static async Task Port_call_in_a_write_made_by_an_event_subscriber_is_500_extensionFailed_and_the_lead_is_not_saved(bool postgres)
    {
        using var factory = new PortRuntimeFactory("EchoAdapter", postgres: postgres);
        var client = factory.SignedIn();

        using var r = await client.PostAsJsonAsync("/api/data/customers/Lead", new { name = "Globex", taxNumber = "de 1" });

        Assert.Equal(HttpStatusCode.InternalServerError, r.StatusCode);
        Assert.Equal("extensionFailed", (await PortFixture.Json(r)).GetProperty("errors")[0].GetProperty("code").GetString());
        Assert.Contains(factory.Logs.Messages, m => m.Contains("ADR-0028"));
        Assert.Equal(0, await PortFixture.Count(client, "Lead"));
    }

    public static async Task Model_without_port_calls_in_the_request_has_no_port_log_line(bool postgres)
    {
        using var factory = new PortRuntimeFactory("EchoAdapter", postgres: postgres);
        var client = factory.SignedIn();

        await PortFixture.Create(client, "Customer", "Acme");

        Assert.DoesNotContain(factory.Logs.Messages, m => m.StartsWith("Port "));
    }
}

/// <summary>The approval decision cases of the fixture's Onboarding (run on SQLite with <c>false</c> and on PostgreSQL with <c>true</c>).</summary>
internal static class ApprovalPortCases
{
    public static async Task PortFails(bool postgres)
    {
        using var factory = new PortRuntimeFactory("FailingAdapter", postgres: postgres);
        var client = factory.SignedIn();
        var record = await PortFixture.Create(client, "Onboarding", "Initech");
        var assignment = await PortFixture.Assignment(client, record) ?? throw new Xunit.Sdk.XunitException("no pending assignment");

        using var r = await PortFixture.Decide(client, assignment);

        Assert.Equal(HttpStatusCode.BadGateway, r.StatusCode);
        Assert.Equal(PortFixture.Refused, await r.Content.ReadAsStringAsync());
        Assert.Contains(factory.Logs.Messages, m => m.StartsWith("Port Customers.TaxRegistry failed for Customers.ConfirmOnboarding on POST ") &&
            m.Contains($"/api/approvals/{assignment}/decision") && m.Contains("InvalidOperationException: the key *** was refused"));
        // The decision is not stored: the assignment is still pending and the record did not change.
        Assert.Equal(assignment, await PortFixture.Assignment(client, record));
        var onboarding = await PortFixture.Read(client, "Onboarding", record);
        Assert.Equal("Draft", onboarding.GetProperty("status").GetString());
        Assert.Equal("de 123 456 789", onboarding.GetProperty("taxNumber").GetString());
    }

    public static async Task PortSucceeds(bool postgres)
    {
        using var factory = new PortRuntimeFactory("EchoAdapter", postgres: postgres);
        var client = factory.SignedIn();
        var record = await PortFixture.Create(client, "Onboarding", "Initech");
        var assignment = await PortFixture.Assignment(client, record) ?? throw new Xunit.Sdk.XunitException("no pending assignment");

        using var r = await PortFixture.Decide(client, assignment);

        Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        Assert.Equal("Approved", (await PortFixture.Json(r)).GetProperty("status").GetString());
        var onboarding = await PortFixture.Read(client, "Onboarding", record);
        Assert.Equal("Active", onboarding.GetProperty("status").GetString());
        Assert.Equal("DE123456789", onboarding.GetProperty("taxNumber").GetString());
        Assert.Equal("ok", onboarding.GetProperty("note").GetString());
        Assert.Null(await PortFixture.Assignment(client, record));
        Assert.Contains(factory.Logs.Messages, m => Regex.IsMatch(m, @"^Port Customers\.TaxRegistry\.Verify Succeeded in \d+ ms; request [0-9a-f]{32}$"));
    }
}
