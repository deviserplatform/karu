namespace Karu.Runtime.Tests;

/// <summary>add-notifications group 7 over HTTP on SQLite; <see cref="PostgresNotificationTriggerApiTests"/> runs the
/// same <see cref="NotificationTriggerApiCases"/> on PostgreSQL.</summary>
public sealed class NotificationTriggerApiTests
{
    [Fact] public Task ApprovalLifecycle() => NotificationTriggerApiCases.ApprovalLifecycle(false);
    [Fact] public Task Rejection() => NotificationTriggerApiCases.Rejection(false);
    [Fact] public Task EventTriggers() => NotificationTriggerApiCases.EventTriggers(false);
    [Fact] public Task SubscriberFailureAfterANotification() => NotificationTriggerApiCases.SubscriberFailureAfterANotification(false);
    [Fact] public Task RolledBackDecisionNotifiesNobody() => NotificationTriggerApiCases.RolledBackDecisionNotifiesNobody(false);
    [Fact] public Task InsertFailure() => NotificationTriggerApiCases.InsertFailure(false);
}
