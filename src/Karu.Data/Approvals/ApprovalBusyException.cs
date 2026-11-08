namespace Karu.Data.Approvals;

/// <summary>Writer-gate acquisition failed before pipeline execution. Safe to expose; never retry a pipeline automatically.</summary>
public sealed class ApprovalBusyException(Exception cause) : Exception("Approval work is busy; try again.", cause)
{
    public string Code => "approvalBusy";
}
