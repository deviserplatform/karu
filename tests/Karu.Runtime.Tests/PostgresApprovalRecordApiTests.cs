namespace Karu.Runtime.Tests;

public sealed class PostgresApprovalRecordApiTests
{
    [PostgresFact] public Task TwoRuns() => ApprovalRecordApiCases.TwoRuns(true);
    [PostgresFact] public Task EmptyStepsAndRemovedDefinition() => ApprovalRecordApiCases.EmptyStepsAndRemovedDefinition(true);
    [PostgresFact] public Task RoleRevoked() => ApprovalRecordApiCases.RoleRevoked(true);
    [PostgresFact] public Task Errors() => ApprovalRecordApiCases.Errors(true);
    [PostgresFact] public Task Parity() => ApprovalRecordApiCases.Parity(true);
}
