namespace Karu.Runtime.Tests;

public sealed class PostgresApprovalPendingApiTests
{
    [PostgresFact] public Task AuthenticationStorageFailure() => ApprovalPendingApiCases.AuthenticationStorageFailure(true);
    [PostgresFact] public Task UnknownKeyBound() => ApprovalPendingApiCases.UnknownKeyBound(true);
    [PostgresFact] public Task Privacy() => ApprovalPendingApiCases.Privacy(true);
    [PostgresFact] public Task Paging() => ApprovalPendingApiCases.Paging(true);
    [PostgresFact] public Task StatusAndLiveness() => ApprovalPendingApiCases.StatusAndLiveness(true);
    [PostgresFact] public Task CurrentRolesAndReadPermission() => ApprovalPendingApiCases.CurrentRolesAndReadPermission(true);
    [PostgresFact] public Task HistoricalDefinition() => ApprovalPendingApiCases.HistoricalDefinition(true);
    [PostgresFact] public Task Authentication() => ApprovalPendingApiCases.Authentication(true);
}
