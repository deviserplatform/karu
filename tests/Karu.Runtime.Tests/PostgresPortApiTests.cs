using System.Diagnostics;
using System.Net;

namespace Karu.Runtime.Tests;

/// <summary>
/// add-connector-ports "Rollback on PostgreSQL" and the approval completion cases of <see cref="PortApiTests"/> on a
/// fresh PostgreSQL schema (<c>--datasource postgres</c>). Every test runs alone (the assembly disables parallelism),
/// and a port call holds the write transaction for at most the binding's one second.
/// </summary>
public sealed class PostgresPortApiTests
{
    [PostgresFact]
    public async Task Slow_adapter_is_502_portFailed_and_the_record_is_unchanged()
    {
        using var factory = new PortRuntimeFactory("SlowAdapter", timeout: "PT1S", postgres: true);
        var client = factory.SignedIn();
        var id = await PortFixture.Create(client, "Customer", "Acme");

        var clock = Stopwatch.StartNew();
        using var r = await PortFixture.Run(client, "VerifyTaxNumber", id);
        clock.Stop();

        Assert.Equal(HttpStatusCode.BadGateway, r.StatusCode);
        Assert.Equal(PortFixture.Refused, await r.Content.ReadAsStringAsync());
        Assert.InRange(clock.Elapsed.TotalSeconds, 0.9, 2.5);
        Assert.Equal("de 123 456 789", (await PortFixture.Read(client, "Customer", id)).GetProperty("taxNumber").GetString());
    }

    [PostgresFact]
    public async Task Throwing_adapter_is_502_and_the_handler_that_calls_the_port_succeeds_on_the_echo_adapter()
    {
        using (var factory = new PortRuntimeFactory("FailingAdapter", postgres: true))
        {
            var client = factory.SignedIn();
            var id = await PortFixture.Create(client, "Customer", "Acme");
            using var r = await PortFixture.Run(client, "VerifyTaxNumber", id);
            Assert.Equal(HttpStatusCode.BadGateway, r.StatusCode);
            Assert.Equal(PortFixture.Refused, await r.Content.ReadAsStringAsync());
            Assert.Equal("de 123 456 789", (await PortFixture.Read(client, "Customer", id)).GetProperty("taxNumber").GetString());
        }
        using (var factory = new PortRuntimeFactory("EchoAdapter", postgres: true))
        {
            var client = factory.SignedIn();
            var id = await PortFixture.Create(client, "Customer", "Acme");
            using var r = await PortFixture.Run(client, "VerifyTaxNumber", id);
            Assert.True(r.StatusCode == HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
            Assert.Equal("DE123456789", (await PortFixture.Read(client, "Customer", id)).GetProperty("taxNumber").GetString());
        }
    }

    [PostgresFact]
    public async Task Approval_decision_whose_completion_command_calls_a_failing_port_is_502_and_the_decision_is_not_stored()
    {
        using var factory = new PortRuntimeFactory("FailingAdapter", postgres: true);
        await ApprovalPortCases.PortFails(factory);
    }

    [PostgresFact]
    public async Task Approval_decision_whose_completion_command_calls_its_port_completes_the_record()
    {
        using var factory = new PortRuntimeFactory("EchoAdapter", postgres: true);
        await ApprovalPortCases.PortSucceeds(factory);
    }
}
