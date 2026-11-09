namespace Karu.Runtime.Tests;

public sealed class ApprovalRecordApiTests
{
    [Fact] public Task TwoRuns() => ApprovalRecordApiCases.TwoRuns(false);
    [Fact] public Task EmptyStepsAndRemovedDefinition() => ApprovalRecordApiCases.EmptyStepsAndRemovedDefinition(false);
    [Fact] public Task RoleRevoked() => ApprovalRecordApiCases.RoleRevoked(false);
    [Fact] public Task Errors() => ApprovalRecordApiCases.Errors(false);
    [Fact] public Task Parity() => ApprovalRecordApiCases.Parity(false);
}
