namespace Karu.Data.Approvals;

/// <summary>Safe activation refusal mapped by the runtime to 422 approvalUnavailable.</summary>
public sealed class ApprovalUnavailableException(string? definition, string? step, bool missingInitiator = false) : Exception(
    missingInitiator ? "Starting an approval requires a signed-in platform user."
        : $"Approval '{definition}' step '{step}' has too few eligible signed-in approvers.")
{
    public string? Definition { get; } = definition;
    public string? Step { get; } = step;
    public bool MissingInitiator { get; } = missingInitiator;
}
