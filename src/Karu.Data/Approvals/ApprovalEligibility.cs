namespace Karu.Data.Approvals;

/// <summary>The one decidability predicate of the record approvals API (design D4): true exactly when
/// GET /api/approvals/pending would list the assignment for the caller. The caller's persisted user, current configured
/// roles and read permission on the live target come from the same read snapshot as the rows; a model-commit mismatch
/// does not clear it (the decision answers 409 modelChanged).</summary>
internal static class ApprovalEligibility
{
    public static bool CanDecide(ApprovalAssignment assignment, ApprovalStep step, ApprovalRequest request,
        long callerUserId, IReadOnlySet<string> currentRoles, bool targetReadable) =>
        targetReadable && assignment.ApproverId == callerUserId
        && assignment.Status == "Pending" && step.Status == "Active" && request.Status == "Pending"
        && (assignment.Source == "Escalation"
            ? step.EscalateRole is { } escalateRole && currentRoles.Contains(escalateRole)
            : step.ApproverKind == "Resolver"
              || step.ApproverKind == "Role" && step.ApproverRole is { } role && currentRoles.Contains(role));
}
