namespace Karu.Runtime.Tests;

public sealed class PostgresNotificationTriggerApiTests
{
    [PostgresFact] public Task ApprovalLifecycle() => NotificationTriggerApiCases.ApprovalLifecycle(true);
    [PostgresFact] public Task Rejection() => NotificationTriggerApiCases.Rejection(true);
    [PostgresFact] public Task EventTriggers() => NotificationTriggerApiCases.EventTriggers(true);
    [PostgresFact] public Task SubscriberFailureAfterANotification() => NotificationTriggerApiCases.SubscriberFailureAfterANotification(true);
    [PostgresFact] public Task RolledBackDecisionNotifiesNobody() => NotificationTriggerApiCases.RolledBackDecisionNotifiesNobody(true);
    [PostgresFact] public Task InsertFailure() => NotificationTriggerApiCases.InsertFailure(true);
}
