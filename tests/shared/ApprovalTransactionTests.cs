using System.Text.Json;
using Karu.Data.Records;
using Karu.Metamodel;

namespace Karu.Tests;

[Collection("Approval writer gate")]
public sealed class ApprovalTransactionTests
{
    [DbFact]
    public void Root_gate_serializes_connections_and_times_out_without_retry()
    {
        using var db = new TestDb();
        var provider2 = db.NewProvider();
        using var owner = provider2 as IDisposable;
        using var held = db.Open();
        using var root = db.Provider.BeginWriteTransaction(held, TimeSpan.FromSeconds(5));
        using var other = provider2.Connections.Open();
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        var error = Assert.ThrowsAny<Exception>(() => provider2.BeginWriteTransaction(other, TimeSpan.FromSeconds(5)));
        Assert.InRange(elapsed.Elapsed.TotalSeconds, 4.5, 8);
        Assert.Equal("Approval work is busy; try again.", error.Message);
        root.Rollback();
        using var released = provider2.BeginWriteTransaction(other, Dialect.ReleasedGateTimeout);
        released.Rollback();
    }

    [DbFact]
    public void Unrestricted_caller_cannot_create_trusted_execution_origin()
    {
        using var db = new TestDb();
        var model = TestSupport.Catalogue();
        var pipeline = new SavePipeline(db.Provider, model);
        using var connection = db.Open();
        using var tx = connection.BeginTransaction();
        var scope = new SaveScope(connection, tx, Caller.Unrestricted, pipeline);
        Assert.Null(scope.PlatformOrigin);
        Assert.Null(scope.Nested("Catalogue.Event", "subscriber").PlatformOrigin);
        Assert.True(scope.AsTrustedPlatform(requestId: 9).Nested().PlatformOrigin is not null);
    }

    [DbFact]
    public void No_collaborator_record_path_remains_usable()
    {
        using var db = new TestDb();
        var entity = TestSupport.Product();
        using (var c = db.Open())
            TestSupport.Exec(c, "CREATE TABLE catalogue_product (id " + Dialect.IdColumn + ", sku TEXT UNIQUE, name TEXT, brand TEXT, category TEXT, price " + Dialect.ApprovalDecimalColumn + ", warranty_months INTEGER, deleted_at " + Dialect.TimestampColumn + ")");
        using var document = JsonDocument.Parse("{\"sku\":\"G8\",\"name\":\"Test\",\"brand\":\"Brand\",\"category\":\"Audio\",\"price\":10,\"warrantyMonths\":1}");
        Assert.NotNull(new RecordService(db.Provider, new AppModel("m", "M", [new FeatureDef("catalogue", "Catalogue", [entity], [])], new DataSourceDef("d", Dialect.Name, null)))
            .Create(entity, document.RootElement).Record);
    }
}
