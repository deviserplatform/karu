namespace Karu.Runtime.Tests;

/// <summary>The PostgreSQL twins of the delivery runtime tests (add-notifications group 9): the worker's plain-transaction
/// claim and result writes, woken by the commit, through the real runtime on a fresh schema.</summary>
public sealed class PostgresNotificationDeliveryTests
{
    [PostgresFact]
    public Task Fixture_adapter_delivers_through_the_runtime_shortly_after_the_commit_through_the_wake() =>
        NotificationDeliveryTests.FixtureAdapterThroughTheWake(true);

    [PostgresFact]
    public Task A_failing_adapter_leaves_the_write_201_and_only_the_delivery_records_the_failure() =>
        NotificationDeliveryTests.FailingAdapterLeavesTheWrite(true);
}
