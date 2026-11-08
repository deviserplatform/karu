using Dapper;
using Karu.Data.Records;
using Karu.Metamodel;

namespace Karu.Data.PostgreSql.Tests;

[Collection("Approval writer gate")]
public sealed class ApprovalTransactionTests
{
    [PostgresFact]
    public void Root_gate_serializes_connections_and_times_out_without_retry()
    {
        using var schema = new PgSchema();
        using var provider2 = schema.NewProvider();
        using var held = schema.Open();
        using var root = schema.Provider.BeginWriteTransaction(held, TimeSpan.FromSeconds(5));
        using var other = provider2.Connections.Open();
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        var error = Assert.ThrowsAny<Exception>(() => provider2.BeginWriteTransaction(other, TimeSpan.FromSeconds(5)));
        Assert.InRange(elapsed.Elapsed.TotalSeconds, 4.5, 8);
        Assert.Equal("Approval work is busy; try again.", error.Message);
        root.Rollback();
        using var released = provider2.BeginWriteTransaction(other, TimeSpan.FromMilliseconds(60));
        released.Rollback();
    }

    [PostgresFact]
    public void Unrestricted_caller_cannot_create_trusted_execution_origin()
    {
        using var schema = new PgSchema();
        var pipeline = new SavePipeline(schema.Provider, TestSupport.Catalogue());
        using var connection = schema.Open();
        using var tx = connection.BeginTransaction();
        var scope = new SaveScope(connection, tx, Caller.Unrestricted, pipeline);
        Assert.Null(scope.PlatformOrigin);
        Assert.Null(scope.Nested("Catalogue.Event", "subscriber").PlatformOrigin);
        Assert.NotNull(scope.AsTrustedPlatform(requestId: 9).Nested().PlatformOrigin);
    }
}