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
        connection.Execute("INSERT INTO karu_approval_request(definition_id, record_key, status, model_commit, requested_by, requested_at, trigger_field, trigger_state) VALUES(@definition, '9223372036854770000', 'Pending', 'old', (SELECT id FROM karu_user), '2026-01-01 00:00:00.123', 'status', 'Draft')", new { definition });
        var renamed = Model([new("catalogue", "Product", [])], [Approval(old: "ItemApproval")]);
        db.Sync(renamed);
        db.Sync(renamed);
        db.Sync(Model(approvals: [Approval()])); // Removing hint is also idempotent.
        Assert.Equal(definition, connection.QuerySingle<long>("SELECT id FROM karu_approval_definition WHERE qualified_name='Catalogue.ProductApproval'"));
        db.Sync(Model([], [])); // No deletion or repointing when declarations disappear.
        Assert.Equal(entity, connection.QuerySingle<long>("SELECT entity_type_id FROM karu_approval_definition"));
        Assert.Equal(definition, connection.QuerySingle<long>("SELECT definition_id FROM karu_approval_request"));
        Assert.Equal("Pending", connection.QuerySingle<string>("SELECT status FROM karu_approval_request"));
        Assert.Equal("9223372036854770000", connection.QuerySingle<string>("SELECT record_key FROM karu_approval_request"));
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

    [Fact] public void Sqlite_notification_rule_rename_and_removal_keep_the_row() => NotificationRules(false);
    [PostgresFact] public void Postgres_notification_rule_rename_and_removal_keep_the_row() => NotificationRules(true);

    private static void NotificationRules(bool postgres)
    {
        using var db = new PlatformTestDatabase(postgres);
        db.Sync(Model(notifications: [Rule("OldRule")]));
        using var connection = db.Provider.Connections.Open();
        var id = connection.QuerySingle<long>("SELECT id FROM karu_notification_definition");
        var renamed = Model(notifications: [Rule("NewRule", old: "OldRule")]);
        db.Sync(renamed);
        db.Sync(renamed); // retained hint: current exists, old absent
        Assert.Equal(id, connection.QuerySingle<long>("SELECT id FROM karu_notification_definition WHERE qualified_name='Catalogue.NewRule'"));
        Assert.Equal(1, connection.QuerySingle<int>("SELECT count(*) FROM karu_notification_definition"));
        // Rule removed: the row stays, nothing is deleted or repointed.
        db.Sync(Model());
        db.Sync(Model());
        Assert.Equal(["Catalogue.NewRule"], connection.Query<string>("SELECT qualified_name FROM karu_notification_definition").ToArray());
        Assert.Equal(id, connection.QuerySingle<long>("SELECT id FROM karu_notification_definition"));
        // The definition carries no entity.
        Assert.Equal(0, connection.QuerySingle<int>("SELECT count(*) FROM karu_approval_definition"));
    }

    [Fact] public void Sqlite_notification_rename_collision_rolls_back() => NotificationCollision(false);
    [PostgresFact] public void Postgres_notification_rename_collision_rolls_back() => NotificationCollision(true);

    private static void NotificationCollision(bool postgres)
    {
        using var db = new PlatformTestDatabase(postgres);
        db.Sync(Model(notifications: [Rule("OldRule"), Rule("NewRule")]));
        using var connection = db.Provider.Connections.Open();
        var error = Assert.ThrowsAny<InvalidOperationException>(() =>
            db.Sync(Model(notifications: [Rule("Inserted"), Rule("NewRule", old: "OldRule")])));
        Assert.Equal("Registry 'Catalogue.NewRule' conflicts with its previous identity.", error.Message);
        Assert.Equal(["Catalogue.NewRule", "Catalogue.OldRule"], connection.Query<string>("SELECT qualified_name FROM karu_notification_definition ORDER BY qualified_name").ToArray());
    }

    [Fact] public void Sqlite_channels_are_registered_once_and_inApp_is_implicit() => Channels(false);
    [PostgresFact] public void Postgres_channels_are_registered_once_and_inApp_is_implicit() => Channels(true);

    private static void Channels(bool postgres)
    {
        using var db = new PlatformTestDatabase(postgres);
        using var connection = db.Provider.Connections.Open();
        db.Sync(Model()); // no binding file: inApp
        db.Sync(Model());
        Assert.Equal(["inApp"], connection.Query<string>("SELECT name FROM karu_notification_channel ORDER BY id").ToArray());
        var inApp = connection.QuerySingle<long>("SELECT id FROM karu_notification_channel");
        db.Sync(Model(), ["inApp", "log"]);
        db.Sync(Model(), ["inApp", "log"]);
        Assert.Equal(["inApp", "log"], connection.Query<string>("SELECT name FROM karu_notification_channel ORDER BY id").ToArray());
        Assert.Equal(inApp, connection.QuerySingle<long>("SELECT id FROM karu_notification_channel WHERE name='inApp'"));
        db.Sync(Model(), ["inApp"]); // a channel removed from the binding keeps its row
        Assert.Equal(2, connection.QuerySingle<int>("SELECT count(*) FROM karu_notification_channel"));
        // Registry sync of the notification tables never touches the entity-type and approval-definition tables.
        Assert.Equal(1, connection.QuerySingle<int>("SELECT count(*) FROM karu_entity_type"));
        Assert.Equal(0, connection.QuerySingle<int>("SELECT count(*) FROM karu_approval_definition"));
    }

    [Fact] public void Sqlite_notification_and_approval_registries_do_not_mix() => NoMixing(false);
    [PostgresFact] public void Postgres_notification_and_approval_registries_do_not_mix() => NoMixing(true);

    private static void NoMixing(bool postgres)
    {
        using var db = new PlatformTestDatabase(postgres);
        db.Sync(Model(approvals: [Approval()], notifications: [Rule("ProductApproval")])); // same qualified name, two registries
        using var connection = db.Provider.Connections.Open();
        Assert.Equal(1, connection.QuerySingle<int>("SELECT count(*) FROM karu_approval_definition"));
        Assert.Equal(1, connection.QuerySingle<int>("SELECT count(*) FROM karu_notification_definition"));
    }

    private static string[] RegistrySnapshot(DbConnection connection) =>
        connection.Query("SELECT id, qualified_name FROM karu_entity_type ORDER BY id").Select(r => $"entity:{r.id}:{r.qualified_name}")
            .Concat(connection.Query("SELECT id, qualified_name, entity_type_id FROM karu_approval_definition ORDER BY id").Select(r => $"definition:{r.id}:{r.qualified_name}:{r.entity_type_id}")).ToArray();

    internal static AppModel Model(IReadOnlyList<EntityDef>? entities = null, IReadOnlyList<ApprovalDef>? approvals = null,
        IReadOnlyList<NotificationDef>? notifications = null) =>
        new("Test", "Test", [new FeatureDef("catalogue", "Catalogue", entities ?? [new("catalogue", "Product", [])]) { Approvals = approvals ?? [], Notifications = notifications ?? [] }],
            new DataSourceDef("default", "sqlite", "unused.db"));

    internal static NotificationDef Rule(string name, string? old = null) => new(name, "catalogue",
        new(NotificationTriggerKind.Event, "Catalogue.ProductCreated"), new(NotificationRecipientKind.Role, "Manager"),
        new Label("catalogue.notifications." + name, "Created"), [], old is null ? null : "Catalogue." + old);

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

    public void Sync(AppModel model, IReadOnlyList<string>? channels = null) => new PlatformMigrationRunner(Provider.PlatformMigrations).Initialize((c, t) =>
        new PlatformRegistrySynchronizer(Provider).Synchronize(model, c, t, channels));

    public void Dispose()
    {
        (Provider as IDisposable)?.Dispose();
        _schema?.Dispose();
        if (_folder is not null) Directory.Delete(_folder, true);
    }
}
