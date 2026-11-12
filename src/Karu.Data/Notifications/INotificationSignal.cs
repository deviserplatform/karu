namespace Karu.Data.Notifications;

/// <summary>Wakes the delivery worker after a commit that may have written deliveries (design D7/D10). Group 9 implements it;
/// <see cref="Approvals.ApprovalRuntimeContext"/> carries it. Waking is cheap and never throws into the caller.</summary>
public interface INotificationSignal
{
    void Wake();
}
