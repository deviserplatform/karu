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

    [PostgresFact]
    public Task A_write_rolled_back_before_delivery_sends_nothing() =>
        NotificationDeliveryTests.A_write_rolled_back_before_delivery_sends_nothingCase(true);

    [PostgresFact]
    public Task A_slow_adapter_does_not_delay_the_response() =>
        NotificationDeliveryTests.A_slow_adapter_does_not_delay_the_responseCase(true);

    [PostgresFact]
    public Task Pending_rows_are_resumed_after_a_restart() =>
        NotificationDeliveryTests.Pending_rows_are_resumed_after_a_restartCase(true);

    [PostgresFact]
    public Task A_row_that_is_not_yet_due_is_left_alone_by_a_restart() =>
        NotificationDeliveryTests.A_row_that_is_not_yet_due_is_left_alone_by_a_restartCase(true);

    [PostgresFact]
    public Task Wake_never_throws_however_often_or_late_it_is_called_and_the_worker_stops_with_the_host() =>
        NotificationDeliveryTests.Wake_never_throws_however_often_or_late_it_is_called_and_the_worker_stops_with_the_hostCase(true);
}
