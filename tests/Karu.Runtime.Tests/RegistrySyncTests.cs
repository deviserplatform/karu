using System.Data.Common;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Platform;
using Karu.Data.PostgreSql;
using Karu.Data.Sqlite;
using Karu.Metamodel;

namespace Karu.Runtime.Tests;

public sealed class RegistrySyncTests
{
    [Fact] public void Sqlite_entity_rename_preserves_identity() => EntityRename(false);
    [PostgresFact] public void Postgres_entity_rename_preserves_identity() => EntityRename(true);

    private static void EntityRename(bool postgres)
    {
        using var db = new PlatformTestDatabase(postgres);
        db.Sync(Model([new("catalogue", "Item", [])]));
        using var connection = db.Provider.Connections.Open();
        var id = connection.QuerySingle<long>("SELECT id FROM karu_entity_type");
        var renamed = Model([new("catalogue", "Product", []) { RenamedFrom = "Catalogue.Item" }]);
        db.Sync(renamed);
        db.Sync(renamed); // Retained hint: current exists, old absent.
        Assert.Equal(id, connection.QuerySingle<long>("SELECT id FROM karu_entity_type WHERE qualified_name='Catalogue.Product'"));
        Assert.Equal(1, connection.QuerySingle<int>("SELECT count(*) FROM karu_entity_type"));
    }

    [Fact] public void Sqlite_definition_rename_retains_history_and_removed_rows() => DefinitionRename(false);
    [PostgresFact] public void Postgres_definition_rename_retains_history_and_removed_rows() => DefinitionRename(true);

    private static void DefinitionRename(bool postgres)
    {
        using var db = new PlatformTestDatabase(postgres);
        db.Sync(Model(approvals: [Approval("ItemApproval")]));
        using var connection = db.Provider.Connections.Open();
        var definition = connection.QuerySingle<long>("SELECT id FROM karu_approval_definition");
        var entity = connection.QuerySingle<long>("SELECT id FROM karu_entity_type");
        connection.Execute("INSERT INTO karu_user(subject, display_name, first_seen_at, last_seen_at) VALUES('dev:manager', 'manager', '2026-01-01 00:00:00.123', '2026-01-01 00:00:00.123')");
        connection.Execute("INSERT INTO karu_approval_request(definition_id, record_id, status, model_commit, requested_by, requested_at, trigger_field, trigger_state) VALUES(@definition, 9223372036854770000, 'Pending', 'old', (SELECT id FROM karu_user), '2026-01-01 00:00:00.123', 'status', 'Draft')", new { definition });
        var renamed = Model([new("catalogue", "Product", [])], [Approval(old: "ItemApproval")]);
        db.Sync(renamed);
        db.Sync(renamed);
        db.Sync(Model(approvals: [Approval()])); // Removing hint is also idempotent.
        Assert.Equal(definition, connection.QuerySingle<long>("SELECT id FROM karu_approval_definition WHERE qualified_name='Catalogue.ProductApproval'"));
        db.Sync(Model([], [])); // No deletion or repointing when declarations disappear.
        Assert.Equal(entity, connection.QuerySingle<long>("SELECT entity_type_id FROM karu_approval_definition"));
        Assert.Equal(definition, connection.QuerySingle<long>("SELECT definition_id FROM karu_approval_request"));
        Assert.Equal("Pending", connection.QuerySingle<string>("SELECT status FROM karu_approval_request"));
        Assert.Equal(9223372036854770000L, connection.QuerySingle<long>("SELECT record_id FROM karu_approval_request"));
    }

    [Fact] public void Sqlite_registry_collision_rolls_back_all_changes() => Collision(false);
    [PostgresFact] public void Postgres_registry_collision_rolls_back_all_changes() => Collision(true);

    private static void Collision(bool postgres)
    {
        foreach (var definitionCollision in new[] { false, true })
        {
            using var db = new PlatformTestDatabase(postgres);
            db.Sync(Model([new("catalogue", "Item", []), new("catalogue", "Product", [])],
                [Approval("OldApproval"), Approval()]));
            using var connection = db.Provider.Connections.Open();
            var before = RegistrySnapshot(connection);
            var attempted = definitionCollision
                ? Model([new("catalogue", "InsertedBeforeConflict", []), new("catalogue", "Product", [])], [Approval(old: "Catalogue.OldApproval")])
                : Model([new("catalogue", "InsertedBeforeConflict", []), new("catalogue", "Product", []) { RenamedFrom = "Item" }]);
            var error = Assert.ThrowsAny<InvalidOperationException>(() => db.Sync(attempted));
            var name = definitionCollision ? "Catalogue.ProductApproval" : "Catalogue.Product";
            Assert.Equal($"Registry '{name}' conflicts with its previous identity.", error.Message);
            Assert.Equal(before, RegistrySnapshot(connection));
            Assert.Equal("registryConflict", error.GetType().GetProperty("Code")?.GetValue(error));
        }
    }

    [Fact] public void Sqlite_definition_rebinding_without_history_is_refused() => Rebinding(false);
    [PostgresFact] public void Postgres_definition_rebinding_without_history_is_refused() => Rebinding(true);

    private static void Rebinding(bool postgres)
    {
        foreach (var rename in new[] { false, true })
        {
            using var db = new PlatformTestDatabase(postgres);
            db.Sync(Model(approvals: [Approval(rename ? "OldApproval" : "ProductApproval")]));
            using var connection = db.Provider.Connections.Open();
            var before = RegistrySnapshot(connection);
            var attempted = Model([new("catalogue", "Other", [])], [Approval(entity: "Catalogue.Other", old: rename ? "OldApproval" : null)]);
            var error = Assert.ThrowsAny<InvalidOperationException>(() => db.Sync(attempted));
            Assert.Equal("Registry 'Catalogue.ProductApproval' conflicts with its previous identity.", error.Message);
            Assert.Equal(before, RegistrySnapshot(connection));
        }
    }

    private static string[] RegistrySnapshot(DbConnection connection) =>
        connection.Query("SELECT id, qualified_name FROM karu_entity_type ORDER BY id").Select(r => $"entity:{r.id}:{r.qualified_name}")
            .Concat(connection.Query("SELECT id, qualified_name, entity_type_id FROM karu_approval_definition ORDER BY id").Select(r => $"definition:{r.id}:{r.qualified_name}:{r.entity_type_id}")).ToArray();

    internal static AppModel Model(IReadOnlyList<EntityDef>? entities = null, IReadOnlyList<ApprovalDef>? approvals = null) =>
        new("Test", "Test", [new FeatureDef("catalogue", "Catalogue", entities ?? [new("catalogue", "Product", [])]) { Approvals = approvals ?? [] }],
            new DataSourceDef("default", "sqlite", "unused.db"));

    internal static ApprovalDef Approval(string name = "ProductApproval", string entity = "Catalogue.Product", string? old = null) =>
        new(name, "catalogue", entity, "status", "Draft", [], new("Catalogue.Publish", []), new("Catalogue.Reject", []), old);
}

/// <summary>Owns only this test's schema or temp directory; providers and pools close before cleanup.</summary>
internal sealed class PlatformTestDatabase : IDisposable
{
    private readonly PgSchema? _schema;
    private readonly string? _folder;
    public IDialectProvider Provider { get; }

    public PlatformTestDatabase(bool postgres)
    {
        if (postgres)
        {
            _schema = new PgSchema();
            Provider = new PostgreSqlProvider(_schema.ConnectionString);
        }
        else
        {
            _folder = TestSupport.NewTempDir();
            Provider = new SqliteProvider(Path.Combine(_folder, "platform.db"));
        }
        Provider.RegisterTypeHandlers();
    }

    public void Sync(AppModel model) => new PlatformMigrationRunner(Provider.PlatformMigrations).Initialize((c, t) =>
        new PlatformRegistrySynchronizer(Provider).Synchronize(model, c, t));

    public void Dispose()
    {
        (Provider as IDisposable)?.Dispose();
        _schema?.Dispose();
        if (_folder is not null) Directory.Delete(_folder, true);
    }
}
