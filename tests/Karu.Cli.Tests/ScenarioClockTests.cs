using System.Globalization;
using System.Text.Json;
using Karu.Data.Audit;
using Karu.Data.Approvals;
using Karu.Data.Notifications;
using Karu.Scenarios;

namespace Karu.Cli.Tests;

[Collection(CliCollection.Name)]
public class ScenarioClockTests
{
    [Fact]
    public void The_scenario_clock_is_a_separate_fixed_time_provider()
    {
        var type = Type.GetType("Karu.Scenarios.FixedScenarioTimeProvider, Karu.Scenarios");
        Assert.NotNull(type);
        var clock = Assert.IsAssignableFrom<TimeProvider>(Activator.CreateInstance(type, new object?[] { null }));
        Assert.Equal(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), clock.GetUtcNow());
        Assert.Equal(clock.GetUtcNow(), clock.GetUtcNow());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("2026-03-04T12:11:12.1234567+02:00")]
    public void Business_commands_users_and_audit_share_the_fixed_clock_without_advancing_it(string? now)
    {
        using var fixture = new ScenarioFixture("context/clock");
        if (now != null)
        {
            var path = Path.Combine(fixture.Root, "features/clock/clock.scenarios.yaml");
            File.WriteAllText(path, File.ReadAllText(path).Replace("name: Frozen clock", "name: Frozen clock\n    now: '" + now + "'", StringComparison.Ordinal));
        }
        var result = ScenarioPreparation.Prepare(fixture.Root, n => n == "KARU_MODEL_COMMIT" ? "clock-test-commit" : null);
        Assert.True(result.Succeeded, string.Join('\n', result.Diagnostics));
        using var suite = result.Suite!;
        using var context = suite.OpenCase(suite.Cases[0]);
        var full = now == null ? new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)
            : DateTimeOffset.Parse(now, CultureInfo.InvariantCulture).UtcDateTime;
        var stored = new DateTime(full.Ticks - full.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);
        var caller = context.CallerFor(suite.Cases[0].Steps[0].Identity);
        var entity = context.Model.FindEntity("Clock.Entry")!;
        var created = context.Records.Create(entity, JsonSerializer.SerializeToElement(new { key = "CLOCK", createdAt = "1999-01-01T01:02:03Z" }), caller);
        Assert.True(created.IsValid);
        Assert.Equal(new DateTime(1999, 1, 1, 1, 2, 3, DateTimeKind.Utc), created.Record!["createdAt"]);
        Assert.Null(created.Record["updatedAt"]);
        var id = Assert.IsType<long>(created.Record["id"]);
        var command = context.Model.FindCommand("clock", "Touch")!;
        for (var i = 0; i < 2; i++)
        {
            var changed = context.Commands.Run(command, id, JsonSerializer.SerializeToElement(new { }), caller);
            Assert.True(changed.IsOk);
            Assert.Equal(stored, changed.Record!["updatedAt"]);
            Assert.Equal(full, context.Clock.GetUtcNow().UtcDateTime);
        }
        var user = context.Users.Find("dev:manager.dev")!;
        Assert.Equal(stored, user.FirstSeenAt);
        Assert.Equal(stored, user.LastSeenAt);
        using var connection = context.Provider.Connections.Open();
        var audit = new AuditTrailWriter(context.Provider).ReadForRecord(connection, null, entity.QualifiedName, id);
        Assert.Equal(3, audit.Count);
        Assert.All(audit, a => { Assert.Equal(stored, a.Entry.OccurredAt); Assert.Equal("clock-test-commit", a.Entry.ModelCommit); });
    }

    [Fact]
    public void Approval_decisions_and_named_and_synthetic_recipient_notifications_use_the_same_clock()
    {
        using var fixture = new ScenarioFixture();
        using var suite = ScenarioPreparation.Prepare(fixture.Root).Suite!;
        using var context = suite.OpenCase(suite.Cases[0]);
        var caller = context.CallerFor(suite.Cases[0].Steps[0].Identity);
        var brand = context.Records.Create(context.Model.FindEntity("Catalogue.Brand")!, JsonSerializer.SerializeToElement(new { name = "Clock brand" }), caller);
        var category = context.Records.Create(context.Model.FindEntity("Catalogue.Category")!, JsonSerializer.SerializeToElement(new { name = "Clock category" }), caller);
        Assert.True(brand.IsValid);
        Assert.True(category.IsValid);
        var product = context.Records.Create(context.Model.FindEntity("Catalogue.Product")!, JsonSerializer.SerializeToElement(new
        {
            sku = "CLOCK", name = "Clock product", brand = brand.Record!["id"], category = category.Record!["id"], price = "100.00", warrantyMonths = 12
        }), caller);
        Assert.True(product.IsValid, string.Join('\n', product.Errors));
        Assert.Equal("Draft", product.Record!["status"]);
        long requestId, assignmentId;
        var repository = new ApprovalRepository(context.Provider);
        using (var connection = context.Provider.Connections.Open())
        using (var transaction = connection.BeginTransaction())
        {
            var request = Assert.Single(repository.Requests(connection, transaction, recordId: (long)product.Record["id"]!));
            requestId = request.Id;
            Assert.Equal(FixedScenarioTimeProvider.DefaultNow.UtcDateTime, request.RequestedAt);
            var step = Assert.Single(repository.Steps(connection, transaction, request.Id));
            Assert.Equal(FixedScenarioTimeProvider.DefaultNow.UtcDateTime, step.ActivatedAt);
            var assignments = repository.Assignments(connection, transaction, step.Id);
            Assert.Equal(context.UserDirectory.ForRole("Manager").Select(a => context.Users.Find(a.Subject)!.Id).Order(), assignments.Select(a => a.ApproverId).Order());
            assignmentId = assignments.Single(a => a.ApproverId == context.Users.Find(caller.Subject!)!.Id).Id;
        }
        var inbox = new NotificationInboxService(context.Provider, context.Model, context.Approvals, context.Clock);
        foreach (var recipient in new[] { caller, context.Identities.Single(a => a.Subject == "dev:manager.dev").Caller })
        {
            var message = Assert.Single(inbox.List(recipient).Items);
            Assert.Equal(FixedScenarioTimeProvider.DefaultNow.UtcDateTime, message.CreatedAt);
            Assert.Equal("Product CLOCK (Clock product) awaits your approval", message.Text);
        }
        context.Decisions.Decide(assignmentId, "Approved", "", caller);
        using var after = context.Provider.Connections.Open();
        using var read = after.BeginTransaction();
        Assert.Equal("Approved", repository.GetRequest(after, read, requestId)!.Status);
        Assert.Equal(FixedScenarioTimeProvider.DefaultNow.UtcDateTime, repository.GetRequest(after, read, requestId)!.CompletedAt);
        Assert.All(new ApprovalAuditWriter(context.Provider).ReadForRequest(after, read, requestId), a =>
            Assert.Equal(FixedScenarioTimeProvider.DefaultNow.UtcDateTime, a.Entry.OccurredAt));
    }
}
