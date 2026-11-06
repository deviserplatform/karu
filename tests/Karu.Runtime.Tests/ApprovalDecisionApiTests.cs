namespace Karu.Runtime.Tests;

/// <summary>POST /api/approvals/{assignmentId}/decision on SQLite; <see cref="PostgresApprovalDecisionApiTests"/> runs
/// the same <see cref="ApprovalDecisionApiCases"/> on PostgreSQL.</summary>
public sealed class ApprovalDecisionApiTests
{
    [Fact] public Task Success() => ApprovalDecisionApiCases.Success(false);
    [Fact] public Task InputValidation() => ApprovalDecisionApiCases.InputValidation(false);
    [Fact] public Task Probing() => ApprovalDecisionApiCases.Probing(false);
    [Fact] public Task EligibilityAndRead() => ApprovalDecisionApiCases.EligibilityAndRead(false);
    [Fact] public Task SettledAndModelChanged() => ApprovalDecisionApiCases.SettledAndModelChanged(false);
    [Fact] public Task CompletionFailures() => ApprovalDecisionApiCases.CompletionFailures(false);
    [Fact] public Task DirectSystemCommand() => ApprovalDecisionApiCases.DirectSystemCommand(false);
    [Fact] public Task ConcurrentFinalDecision() => ApprovalDecisionApiCases.ConcurrentFinalDecision(false);
    [Fact] public Task LockContention() => ApprovalDecisionApiCases.LockContention(false);
}
