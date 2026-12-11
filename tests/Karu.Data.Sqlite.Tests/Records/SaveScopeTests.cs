using System.Text.Json;
using Dapper;
using Karu.Data.Migrations;
using Karu.Data.Records;
using Karu.Data.Sqlite.Tests.Migrations;
using Karu.Metamodel;

namespace Karu.Data.Sqlite.Tests.Records;

/// <summary>add-handlers-and-events D7 (group 3): the write cores run inside a caller-owned <see cref="SaveScope"/>
/// and never commit; the scope's owner commits or rolls back.</summary>
public class SaveScopeTests : IDisposable
{
    private readonly MigrationTestSupport.Workspace _ws = new();
    private readonly EntityDef _product = TestSupport.Product();
    private readonly CommandDef _stamp;
    private readonly AppModel _model;
    private readonly SavePipeline _pipeline;

    public SaveScopeTests()
    {
        _ws.AddProductMigration();
        Assert.True(new MigrationRunner(_ws.Provider).Migrate(_ws.SqliteDir).Succeeded);
        _stamp = new CommandDef("StampBrand", "catalogue", "Catalogue.Product", CommandKind.Custom, null, null,
            [], [new SetDef("brand", SetToken.User)], []);
        _model = new AppModel("backoffice", "Back office",
            [new FeatureDef("catalogue", "Catalogue", [_product], []) { Commands = [_stamp] }],
            new DataSourceDef("default", "sqlite", null));
        _pipeline = new SavePipeline(_ws.Provider, _model);
    }

    public void Dispose() => _ws.Dispose();

    private static JsonElement Json(string s) => JsonDocument.Parse(s).RootElement;

    private static JsonElement Body(string sku) =>
        Json($$"""{"sku":"{{sku}}","name":"Item","brand":"Lumina","category":"Audio","price":"10.00","warrantyMonths":12}""");

    private static readonly Caller Mia = new("mia", new HashSet<string>());

    /// <summary>Live rows as another connection sees them (committed data only).</summary>
    private long Committed()
    {
        using var c = _ws.Provider.Connections.Open();
        return c.ExecuteScalar<long>("SELECT COUNT(*) FROM catalogue_product WHERE deleted_at IS NULL");
    }

    [Fact]
    public void Two_creates_in_one_scope_commit_together()
    {
        using var connection = _ws.Provider.Connections.Open();
        using var tx = connection.BeginTransaction();
        var scope = new SaveScope(connection, tx, Caller.Unrestricted, _pipeline);

        var first = _pipeline.Create(scope, _product, Body("A-1"));
        var second = _pipeline.Create(scope, _product, Body("A-2"));
        Assert.Equal(WriteStatus.Ok, first.Status);
        Assert.Equal(WriteStatus.Ok, second.Status);
        Assert.NotEqual(first.Id, second.Id);
        Assert.Empty(first.Errors);
        Assert.Equal(0, Committed());

        tx.Commit();
        Assert.Equal(2, Committed());
    }

    [Fact]
    public void A_scope_rolled_back_after_a_successful_core_create_leaves_no_row()
    {
        using (var connection = _ws.Provider.Connections.Open())
        using (var tx = connection.BeginTransaction())
        {
            var outcome = _pipeline.Create(new SaveScope(connection, tx, Caller.Unrestricted, _pipeline), _product, Body("B-1"));
            Assert.True(outcome.IsOk);
            tx.Rollback();
        }
        Assert.Equal(0, Committed());
    }

    [Fact]
    public void Nested_scope_shares_connection_transaction_caller_and_pipeline_one_level_deeper()
    {
        using var connection = _ws.Provider.Connections.Open();
        using var tx = connection.BeginTransaction();
        var scope = new SaveScope(connection, tx, Mia, _pipeline);
        var nested = scope.Nested();

        Assert.Equal(0, scope.Depth);
        Assert.Equal(1, nested.Depth);
        Assert.Equal(2, nested.Nested().Depth);
        Assert.Same(connection, nested.Connection);
        Assert.Same(tx, nested.Transaction);
        Assert.Same(Mia, nested.Caller);
        Assert.Same(_pipeline, nested.Pipeline);

        // A nested write sees the outer one and goes with its transaction.
        var outer = _pipeline.Create(scope, _product, Body("C-1"));
        var run = _pipeline.Run(nested, _stamp, outer.Id!.AsInt64(), default);
        Assert.Equal(WriteStatus.Ok, run.Status);
        Assert.Equal("mia", connection.ExecuteScalar<string>("SELECT brand FROM catalogue_product WHERE id = @id", new { id = outer.Id!.AsInt64() }, tx));
        tx.Rollback();
        Assert.Equal(0, Committed());
    }

    [Fact]
    public void A_core_never_commits()
    {
        long id;
        using (var setup = _ws.Provider.Connections.Open())
        using (var tx = setup.BeginTransaction())
        {
            id = _pipeline.Create(new SaveScope(setup, tx, Caller.Unrestricted, _pipeline), _product, Body("D-1")).Id!.AsInt64();
            tx.Commit();
        }

        using var connection = _ws.Provider.Connections.Open();
        var cores = new (string Name, Func<SaveScope, WriteOutcome> Core)[]
        {
            ("create", s => _pipeline.Create(s, _product, Body("D-2"))),
            ("update", s => _pipeline.Update(s, _product, id, Body("D-1X"))),
            ("run", s => _pipeline.Run(s, _stamp, id, default)),
            ("delete", s => _pipeline.Delete(s, _product, id)),
        };
        foreach (var (name, core) in cores)
        {
            using var tx = connection.BeginTransaction();
            var outcome = core(new SaveScope(connection, tx, Mia, _pipeline));
            Assert.True(outcome.IsOk, name);
            Assert.Same(connection, tx.Connection); // still open: a committed or rolled-back transaction has none
            tx.Rollback();
        }

        using var check = _ws.Provider.Connections.Open();
        var row = check.QuerySingle<(string Sku, string Brand)>(
            "SELECT sku AS Sku, brand AS Brand FROM catalogue_product WHERE deleted_at IS NULL");
        Assert.Equal(("D-1", "Lumina"), row);
    }

    [Fact]
    public void A_unique_violation_is_an_invalid_outcome_and_the_scope_can_still_roll_back()
    {
        using var connection = _ws.Provider.Connections.Open();
        using var tx = connection.BeginTransaction();
        var scope = new SaveScope(connection, tx, Caller.Unrestricted, _pipeline);
        Assert.True(_pipeline.Create(scope, _product, Body("E-1")).IsOk);

        var duplicate = _pipeline.Create(scope.Nested(), _product, Body("E-1"));
        Assert.Equal(WriteStatus.Invalid, duplicate.Status);
        Assert.Null(duplicate.Id);
        Assert.Equal([new FieldError("sku", "unique", "Sku is already used.")], duplicate.Errors);
        tx.Rollback();
        Assert.Equal(0, Committed());
    }
}
