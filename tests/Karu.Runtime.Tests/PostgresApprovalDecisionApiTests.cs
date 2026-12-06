namespace Karu.Runtime.Tests;

/// <summary>LockContention holds the database-wide write gate for five seconds, so the class runs alone.</summary>
[Collection(ApprovalGateHolderCollection.Name)]
public sealed class PostgresApprovalDecisionApiTests
{
    [PostgresFact] public Task Success() => ApprovalDecisionApiCases.Success(true);
    [PostgresFact] public Task InputValidation() => ApprovalDecisionApiCases.InputValidation(true);
    [PostgresFact] public Task Probing() => ApprovalDecisionApiCases.Probing(true);
    [PostgresFact] public Task EligibilityAndRead() => ApprovalDecisionApiCases.EligibilityAndRead(true);
    [PostgresFact] public Task SettledAndModelChanged() => ApprovalDecisionApiCases.SettledAndModelChanged(true);
    [PostgresFact] public Task CompletionFailures() => ApprovalDecisionApiCases.CompletionFailures(true);
    [PostgresFact] public Task DirectSystemCommand() => ApprovalDecisionApiCases.DirectSystemCommand(true);
    [PostgresFact] public Task ConcurrentFinalDecision() => ApprovalDecisionApiCases.ConcurrentFinalDecision(true);
    [PostgresFact] public Task LockContention() => ApprovalDecisionApiCases.LockContention(true);
}
