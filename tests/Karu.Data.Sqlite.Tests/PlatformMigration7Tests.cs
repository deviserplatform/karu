using Karu.Extensions.Sdk;
using System.Data.Common;
using Dapper;
using Karu.Data.Approvals;
using Karu.Data.Commands;
using Karu.Data.Dialect;
using Karu.Data.Notifications;
using Karu.Data.Platform;
using Karu.Data.SqlKata;
using Karu.Metamodel;
using Xunit;

namespace Karu.Data.Sqlite.Tests;

/// <summary>Platform migration 7 on SQLite (add-record-keys D12): the five record columns become text, every row keeps its id and key,
/// foreign keys stay on and a failing script leaves version 6 in place.</summary>
public sealed class PlatformMigration7Tests
{
    private const string At = "'2026-01-01 00:00:00.123'";
    private static readonly string Hash = new('a', 64);

    /// <summary>Scripts 1 to 6 only: a platform database at version 6.</summary>
    private sealed class Partial(IPlatformMigrationProvider inner, int upTo) : IPlatformMigrationProvider
    {
        public IReadOnlyList<PlatformScript> Scripts => inner.Scripts.Where(script => script.Version <= upTo).ToArray();
        public string CreateJournal => inner.CreateJournal;
        public string ReadJournal => inner.ReadJournal;
        public string InsertJournal => inner.InsertJournal;
        public DbConnection OpenConnection() => inner.OpenConnection();
        public DbTransaction BeginInitialization(DbConnection connection) => inner.BeginInitialization(connection);
    }

    /// <summary>The real provider with script 7 replaced; the session hook stays, as in production.</summary>
    private sealed class Replacing(IPlatformMigrationProvider inner, PlatformScript replacement) : IPlatformMigrationProvider
    {
        public IReadOnlyList<PlatformScript> Scripts => inner.Scripts.Select(script => script.Version == replacement.Version ? replacement : script).ToArray();
        public string CreateJournal => inner.CreateJournal;
        public string ReadJournal => inner.ReadJournal;
        public string InsertJournal => inner.InsertJournal;
        public DbConnection OpenConnection() => inner.OpenConnection();
        public DbTransaction BeginInitialization(DbConnection connection) => inner.BeginInitialization(connection);
        public IMigrationSessionSql? Session => inner.Session;
    }

    /// <summary>One row of every table that touches record 42, in the version 6 column names.</summary>
    private static readonly string[] Seed =
    [
        $"INSERT INTO karu_user(subject,display_name,first_seen_at,last_seen_at) VALUES('dev:a','A',{At},{At})",
        "INSERT INTO karu_entity_type(qualified_name) VALUES('Catalogue.Product')",
        "INSERT INTO karu_approval_definition(qualified_name,entity_type_id) VALUES('Catalogue.Review',1)",
        $"INSERT INTO karu_approval_request(definition_id,record_id,status,model_commit,requested_by,requested_at,trigger_field,trigger_state) VALUES(1,42,'Pending','c1',1,{At},'status','Draft')",
        "INSERT INTO karu_approval_step(request_id,step_no,step_name,rule,status,approver_kind,approver_role) VALUES(1,1,'Manager','any','Active','Role','Manager')",
        "INSERT INTO karu_approval_assignment(step_id,approver_id,status) VALUES(1,1,'Pending')",
        $"INSERT INTO karu_approval_audit(request_id,assignment_id,action,actor_id,actor_kind,target_entity_type_id,target_record_id,request_model_commit,execution_model_commit,occurred_at) VALUES(1,NULL,'RecordCreated',NULL,'System',1,42,'c1','c1',{At})",
        $"INSERT INTO karu_audit_entry(entity_type_id,record_id,action,actor_kind,model_commit,occurred_at) VALUES(1,42,'Created','System','c1',{At})",
        $"INSERT INTO karu_audit_entry(entity_type_id,record_id,action,actor_kind,cause_entry_id,model_commit,occurred_at) VALUES(1,43,'Updated','System',1,'c1',{At})",
        "INSERT INTO karu_audit_change(entry_id,field_name,old_value,new_value) VALUES(1,'name',NULL,'x')",
        "INSERT INTO karu_notification_definition(qualified_name) VALUES('Catalogue.Assigned')",
        "INSERT INTO karu_notification_channel(name) VALUES('inApp')",
        $"INSERT INTO karu_notification(definition_id,recipient_id,entity_type_id,record_id,message_key,message_text,created_at) VALUES(1,1,1,42,'k','text',{At})",
        $"INSERT INTO karu_notification_delivery(notification_id,channel_id,status,attempts,next_attempt_at) VALUES(1,1,'Pending',0,{At})",
        $"INSERT INTO karu_command_request(entity_type_id,record_id,command_name,request_key,actor_id,input_hash,created_at) VALUES(1,42,'Catalogue.Publish','k1',1,'{Hash}',{At})",
        // A row inserted and deleted again leaves sqlite_sequence ahead of max(id): the migration must keep the sequence, not max(id).
        $"INSERT INTO karu_command_request(entity_type_id,record_id,command_name,request_key,actor_id,input_hash,created_at) VALUES(1,43,'Catalogue.Publish','gone',1,'{Hash}',{At})",
        "DELETE FROM karu_command_request WHERE request_key='gone'",
    ];

    private static readonly string[] Tables =
    [
        "karu_user", "karu_entity_type", "karu_approval_definition", "karu_approval_request", "karu_approval_step", "karu_approval_assignment",
        "karu_approval_audit", "karu_audit_entry", "karu_audit_change", "karu_notification_definition", "karu_notification_channel",
        "karu_notification", "karu_notification_delivery", "karu_command_request", "karu_platform_migrations",
    ];

    private static readonly string[] KeyIndexes =
        ["ix_karu_approval_request_record", "ix_karu_audit_entry_record", "ux_karu_approval_request_pending"];

    private static void Upgrade(TestSupport.TempDb temp) => new PlatformMigrationRunner(temp.Provider.PlatformMigrations).Initialize();

    private static string[] Snapshot(DbConnection db, string table) =>
        db.Query($"SELECT * FROM {table} ORDER BY 1").Cast<IDictionary<string, object?>>()
            .Select(row => string.Join("|", row.Select(pair => (pair.Key == "record_id" ? "record_key" : pair.Key == "target_record_id" ? "target_record_key" : pair.Key) + "=" + pair.Value))).ToArray();

    /// <summary>The catalog: five text key columns, no <c>record_id</c> anywhere, every index and check on the key, no leftover <c>_new</c> table.</summary>
    private static void AssertKeyedCatalog(DbConnection db)
    {
        foreach (var (table, column) in new[] { ("karu_approval_request", "record_key"), ("karu_approval_audit", "target_record_key"), ("karu_audit_entry", "record_key"),
                     ("karu_notification", "record_key"), ("karu_command_request", "record_key") })
        {
            var info = db.Query($"PRAGMA table_info('{table}')").ToList();
            Assert.Equal("TEXT", Assert.Single(info, row => (string)row.name == column).type);
            Assert.DoesNotContain(info, row => ((string)row.name).EndsWith("record_id", StringComparison.Ordinal));
        }
        Assert.Equal(0, db.QuerySingle<int>("SELECT count(*) FROM sqlite_master WHERE sql LIKE '%record_id%'"));
        Assert.Equal(0, db.QuerySingle<int>("SELECT count(*) FROM sqlite_master WHERE name LIKE '%\\_new' ESCAPE '\\'"));
        var indexes = db.Query<string>("SELECT name FROM sqlite_master WHERE type='index' AND sql IS NOT NULL").ToArray();
        foreach (var index in new[] { "ix_karu_approval_audit_request", "ix_karu_approval_request_record", "ix_karu_approval_request_requested_by", "ix_karu_audit_entry_actor",
                     "ix_karu_audit_entry_cause", "ix_karu_audit_entry_record", "ix_karu_notification_recipient", "ix_karu_notification_unread", "ux_karu_approval_request_pending" })
            Assert.Contains(index, indexes);
        foreach (var index in KeyIndexes)
            Assert.Contains("record_key", db.QuerySingle<string>("SELECT sql FROM sqlite_master WHERE name=@index", new { index }));
        Assert.Contains("(definition_id,record_key) WHERE status='Pending'", db.QuerySingle<string>("SELECT sql FROM sqlite_master WHERE name='ux_karu_approval_request_pending'"));
        Assert.Contains("UNIQUE (entity_type_id, record_key, command_name, request_key)", db.QuerySingle<string>("SELECT sql FROM sqlite_master WHERE name='karu_command_request'"));
        Assert.Contains("CHECK(record_key <> '')", db.QuerySingle<string>("SELECT sql FROM sqlite_master WHERE name='karu_command_request'"));
        Assert.Contains("(target_entity_type_id IS NULL)=(target_record_key IS NULL)", db.QuerySingle<string>("SELECT sql FROM sqlite_master WHERE name='karu_approval_audit'"));
        Assert.Contains("(entity_type_id IS NULL) = (record_key IS NULL)", db.QuerySingle<string>("SELECT sql FROM sqlite_master WHERE name='karu_notification'"));
    }

    private static void Rejected(DbConnection db, string sql) => Assert.ThrowsAny<DbException>(() => db.Execute(sql));

    /// <summary>Pending uniqueness on the key and the non-empty command request check, on integer, uuid and string keys.</summary>
    private static void AssertKeyRules(DbConnection db)
    {
        const string request = "INSERT INTO karu_approval_request(definition_id,record_key,status,model_commit,requested_by,requested_at,trigger_field,trigger_state) VALUES(1,'{0}','{1}','c1',1,'2026-01-01 00:00:00.123','status','Draft')";
        foreach (var key in new[] { "7", "0b6d1c52-5f6c-4a42-9a5f-0d2f3a1e4b11", "AB-1" })
        {
            Assert.Equal(1, db.Execute(string.Format(request, key, "Pending")));
            Rejected(db, string.Format(request, key, "Pending"));
            Assert.Equal(1, db.Execute(string.Format(request, key, "Approved")));
        }
        // The text '7' and '07' are different keys; only the pending state is unique.
        Assert.Equal(1, db.Execute(string.Format(request, "07", "Pending")));
        const string command = "INSERT INTO karu_command_request(entity_type_id,record_key,command_name,request_key,actor_id,input_hash,created_at) VALUES(1,'{0}','Catalogue.Publish','{1}',1,'{2}','2026-01-01 00:00:00.123')";
        Rejected(db, string.Format(command, "", "k9", Hash));
        Assert.Equal(1, db.Execute(string.Format(command, "AB-1", "k9", Hash)));
        Rejected(db, string.Format(command, "AB-1", "k9", Hash));
        // The both-or-neither checks follow the rename.
        Rejected(db, "INSERT INTO karu_notification(definition_id,recipient_id,entity_type_id,record_key,message_key,message_text,created_at) VALUES(1,1,1,NULL,'k','t','2026-01-01 00:00:00.123')");
        Rejected(db, "INSERT INTO karu_notification(definition_id,recipient_id,entity_type_id,record_key,message_key,message_text,created_at) VALUES(1,1,NULL,'5','k','t','2026-01-01 00:00:00.123')");
        Rejected(db, "INSERT INTO karu_approval_audit(request_id,action,actor_kind,target_entity_type_id,target_record_key,request_model_commit,execution_model_commit,occurred_at) VALUES(1,'RecordCreated','System',1,NULL,'c','c','2026-01-01 00:00:00.123')");
        Rejected(db, "INSERT INTO karu_approval_audit(request_id,action,actor_kind,target_entity_type_id,target_record_key,request_model_commit,execution_model_commit,occurred_at) VALUES(1,'RecordCreated','System',NULL,'5','c','c','2026-01-01 00:00:00.123')");
    }

    [Fact]
    public void Upgrade_from_version_6_with_rows_keeps_every_row_with_key_42_and_the_sequences()
    {
        using var temp = new TestSupport.TempDb();
        new PlatformMigrationRunner(new Partial(temp.Provider.PlatformMigrations, 6)).Initialize();
        using var db = temp.Open();
        foreach (var sql in Seed) db.Execute(sql);
        Assert.Equal([1, 2, 3, 4, 5, 6], db.Query<int>("SELECT version FROM karu_platform_migrations ORDER BY version"));
        var before = Tables.ToDictionary(table => table, table => Snapshot(db, table));
        var sequences = db.Query<string>("SELECT name || '=' || seq FROM sqlite_sequence ORDER BY name").ToArray();
        Assert.Contains("karu_command_request=2", sequences);

        Upgrade(temp);

        Assert.Equal([1, 2, 3, 4, 5, 6, 7], db.Query<int>("SELECT version FROM karu_platform_migrations ORDER BY version"));
        Assert.Equal("0007_record_keys.sql", db.QuerySingle<string>("SELECT name FROM karu_platform_migrations WHERE version=7"));
        // Every row is kept, id for id, and the key of record 42 reads '42' as text.
        foreach (var table in Tables.Where(table => table != "karu_platform_migrations"))
            Assert.Equal(before[table], Snapshot(db, table));
        foreach (var (table, column) in new[] { ("karu_approval_request", "record_key"), ("karu_approval_audit", "target_record_key"), ("karu_audit_entry", "record_key"),
                     ("karu_notification", "record_key"), ("karu_command_request", "record_key") })
        {
            Assert.Equal("text", db.QuerySingle<string>($"SELECT typeof({column}) FROM {table} ORDER BY id LIMIT 1"));
            Assert.Equal("42", db.QuerySingle<string>($"SELECT {column} FROM {table} ORDER BY id LIMIT 1"));
        }
        Assert.Equal(["42", "43"], db.Query<string>("SELECT record_key FROM karu_audit_entry ORDER BY id"));
        Assert.Equal(1L, db.QuerySingle<long>("SELECT cause_entry_id FROM karu_audit_entry WHERE id=2"));
        // sqlite_sequence is kept (2 for the command requests, although only id 1 remains).
        Assert.Equal(sequences, db.Query<string>("SELECT name || '=' || seq FROM sqlite_sequence ORDER BY name").ToArray());
        Assert.Empty(db.Query("PRAGMA foreign_key_check"));
        Assert.Equal(1L, db.QuerySingle<long>("PRAGMA foreign_keys"));
        AssertKeyedCatalog(db);
        AssertKeyRules(db);
        Assert.Equal(3L, db.QuerySingle<long>("SELECT id FROM karu_command_request WHERE record_key='AB-1'"));
    }

    [Fact]
    public void Record_approvals_notification_inbox_and_idempotent_replay_of_record_42_work_after_the_upgrade()
    {
        using var temp = new TestSupport.TempDb();
        new PlatformMigrationRunner(new Partial(temp.Provider.PlatformMigrations, 6)).Initialize();
        using (var seed = temp.Open()) foreach (var sql in Seed) seed.Execute(sql);
        Upgrade(temp);
        using var db = temp.Open();
        using var transaction = db.BeginTransaction();

        var request = Assert.Single(new ApprovalRepository(temp.Provider).Requests(db, transaction, definitionId: 1, recordId: 42));
        Assert.Equal((1L, RecordKey.Of(42L), "Pending"), (request.Id, request.RecordId, request.Status));
        Assert.Empty(new ApprovalRepository(temp.Provider).Requests(db, transaction, definitionId: 1, recordId: 43));

        var inbox = Assert.Single(new NotificationStore(temp.Provider).List(db, transaction, recipientId: 1, page: 1, size: 10));
        Assert.Equal(RecordKey.Of(42L), inbox.RecordId);

        var store = new CommandRequestStore(temp.Provider);
        var replay = new CommandRequest("Catalogue.Product", 42, "Catalogue.Publish", "k1", 1, Hash);
        Assert.Equal(RequestMatch.Replay, store.Find(db, transaction, replay));
        Assert.Equal(RequestMatch.Reused, store.Find(db, transaction, replay with { InputHash = new string('b', 64) }));
        Assert.Equal(RequestMatch.New, store.Find(db, transaction, replay with { RecordId = 43 }));
        store.Record(db, transaction, replay with { RecordId = 43 }, DateTime.UtcNow);
        Assert.Equal(RequestMatch.Replay, store.Find(db, transaction, replay with { RecordId = 43 }));
        Assert.Equal("43", db.QuerySingle<string>("SELECT record_key FROM karu_command_request WHERE request_key='k1' AND record_key<>'42'", transaction: transaction));
    }

    [Fact]
    public void Fresh_database_gets_the_text_key_columns_and_the_same_rules()
    {
        using var temp = new TestSupport.TempDb();
        Upgrade(temp);
        Upgrade(temp);
        using var db = temp.Open();
        Assert.Equal([1, 2, 3, 4, 5, 6, 7], db.Query<int>("SELECT version FROM karu_platform_migrations ORDER BY version"));
        Assert.Equal(1L, db.QuerySingle<long>("PRAGMA foreign_keys"));
        AssertKeyedCatalog(db);
        db.Execute($"INSERT INTO karu_user(subject,display_name,first_seen_at,last_seen_at) VALUES('dev:a','A',{At},{At})");
        db.Execute("INSERT INTO karu_entity_type(qualified_name) VALUES('Catalogue.Product')");
        db.Execute("INSERT INTO karu_approval_definition(qualified_name,entity_type_id) VALUES('Catalogue.Review',1)");
        db.Execute($"INSERT INTO karu_approval_request(definition_id,record_key,status,model_commit,requested_by,requested_at,trigger_field,trigger_state) VALUES(1,'1','Approved','c1',1,{At},'status','Draft')");
        AssertKeyRules(db);
    }

    [Fact]
    public void A_business_view_over_a_parenthesized_join_does_not_stop_the_rebuilds()
    {
        // SQLite's RENAME re-parses every view and refuses this one ("no such column: oi.quantity"); without
        // legacy_alter_table the 0004 and 0007 rebuilds failed on samples/legacy-orders.
        using var temp = new TestSupport.TempDb();
        using (var setup = temp.Open())
            setup.Execute("""
                CREATE TABLE rk_products (product_id INTEGER PRIMARY KEY, product_name TEXT NOT NULL);
                CREATE TABLE rk_orders (order_id INTEGER PRIMARY KEY, cancelled_at TEXT);
                CREATE TABLE rk_order_items (order_item_id INTEGER PRIMARY KEY, order_id INTEGER NOT NULL REFERENCES rk_orders (order_id),
                    product_id INTEGER NOT NULL REFERENCES rk_products (product_id), quantity INTEGER NOT NULL);
                CREATE VIEW rk_product_sales AS
                SELECT p.product_id, COALESCE(SUM(oi.quantity), 0) AS units_sold
                FROM rk_products p
                LEFT JOIN (rk_order_items oi JOIN rk_orders o ON o.order_id = oi.order_id AND o.cancelled_at IS NULL)
                       ON oi.product_id = p.product_id
                GROUP BY p.product_id;
                """);
        Upgrade(temp);
        using var db = temp.Open();
        Assert.Equal([1, 2, 3, 4, 5, 6, 7], db.Query<int>("SELECT version FROM karu_platform_migrations ORDER BY version"));
        AssertKeyedCatalog(db);
        Assert.Equal(1L, db.QuerySingle<long>("SELECT count(*) FROM sqlite_master WHERE name = 'ix_karu_approval_audit_request'"));
        Assert.Equal(0L, db.QuerySingle<long>("PRAGMA legacy_alter_table"));
        Assert.Equal(1L, db.QuerySingle<long>("PRAGMA foreign_keys"));
    }

    [Fact]
    public void A_script_failing_after_the_first_rebuild_exits_with_the_platform_error_leaves_version_6_and_foreign_keys_on()
    {
        using var temp = new TestSupport.TempDb();
        new PlatformMigrationRunner(new Partial(temp.Provider.PlatformMigrations, 6)).Initialize();
        using var db = temp.Open();
        foreach (var sql in Seed) db.Execute(sql);
        var before = Tables.ToDictionary(table => table, table => Snapshot(db, table));
        var sequences = db.Query<string>("SELECT name || '=' || seq FROM sqlite_sequence ORDER BY name").ToArray();

        // 0007 up to the end of its first rebuild (the request table), then a statement that fails.
        var real = temp.Provider.PlatformMigrations.Scripts.Single(script => script.Version == 7);
        var firstRebuild = real.Sql[..real.Sql.IndexOf("CREATE TABLE karu_approval_audit_new", StringComparison.Ordinal)];
        Assert.Contains("ALTER TABLE karu_approval_request_new RENAME TO karu_approval_request;", firstRebuild);
        var broken = real with { Sql = firstRebuild + "\nTHIS IS NOT SQL;\n" };
        var error = Assert.Throws<PlatformMigrationException>(() => new PlatformMigrationRunner(new Replacing(temp.Provider.PlatformMigrations, broken)).Initialize());
        Assert.Equal("0007_record_keys.sql", error.ScriptName);

        using var after = temp.Open();
        Assert.Equal([1, 2, 3, 4, 5, 6], after.Query<int>("SELECT version FROM karu_platform_migrations ORDER BY version"));
        Assert.Equal(1L, after.QuerySingle<long>("PRAGMA foreign_keys"));
        Assert.Equal(1L, db.QuerySingle<long>("PRAGMA foreign_keys"));
        // The first rebuild rolled back with the rest: the old columns, the old rows, the old sequences.
        Assert.Equal(1, after.QuerySingle<int>("SELECT count(*) FROM pragma_table_info('karu_approval_request') WHERE name='record_id' AND type='INTEGER'"));
        Assert.Equal(0, after.QuerySingle<int>("SELECT count(*) FROM sqlite_master WHERE name LIKE '%\\_new' ESCAPE '\\'"));
        foreach (var table in Tables.Where(table => table != "karu_platform_migrations"))
            Assert.Equal(before[table], Snapshot(after, table));
        Assert.Equal(sequences, after.Query<string>("SELECT name || '=' || seq FROM sqlite_sequence ORDER BY name").ToArray());

        // The real script then applies from the same state.
        Upgrade(temp);
        Assert.Equal([1, 2, 3, 4, 5, 6, 7], after.Query<int>("SELECT version FROM karu_platform_migrations ORDER BY version"));
        Assert.Equal("42", after.QuerySingle<string>("SELECT record_key FROM karu_approval_request"));
    }

    [Fact]
    public void A_broken_reference_on_a_platform_table_fails_the_migration_and_rolls_the_rebuilds_back()
    {
        using var temp = new TestSupport.TempDb();
        new PlatformMigrationRunner(new Partial(temp.Provider.PlatformMigrations, 6)).Initialize();
        using var db = temp.Open();
        foreach (var sql in Seed) db.Execute(sql);
        db.Execute("PRAGMA foreign_keys = OFF");
        db.Execute("INSERT INTO karu_user_role(user_id, role) VALUES(999, 'Sales')");
        db.Execute("PRAGMA foreign_keys = ON");

        var error = Assert.Throws<PlatformMigrationException>(() => Upgrade(temp));

        Assert.Equal("Platform migration 0007_record_keys.sql left broken references in karu_user_role", error.Message);
        Assert.Equal([1, 2, 3, 4, 5, 6], db.Query<int>("SELECT version FROM karu_platform_migrations ORDER BY version"));
        Assert.Equal(1, db.QuerySingle<int>("SELECT count(*) FROM pragma_table_info('karu_audit_entry') WHERE name='record_id'"));
        Assert.Equal(1L, db.QuerySingle<long>("PRAGMA foreign_keys"));
    }

    [Fact]
    public void The_pending_approval_comparison_casts_the_target_key_to_text_for_integer_and_text_keys()
    {
        using var temp = new TestSupport.TempDb();
        Upgrade(temp);
        using var db = temp.Open();
        db.Execute($"INSERT INTO karu_user(subject,display_name,first_seen_at,last_seen_at) VALUES('dev:a','A',{At},{At})");
        db.Execute("INSERT INTO karu_entity_type(qualified_name) VALUES('Legacy.Item'),('Legacy.Territory')");
        db.Execute("INSERT INTO karu_approval_definition(qualified_name,entity_type_id) VALUES('Legacy.ItemReview',1),('Legacy.TerritoryReview',2)");
        db.Execute("CREATE TABLE items (item_id INTEGER PRIMARY KEY, label TEXT); INSERT INTO items VALUES (42, 'x')");
        db.Execute("CREATE TABLE territories (code TEXT PRIMARY KEY, label TEXT); INSERT INTO territories VALUES ('AB-1', 'x'), ('7', 'y')");
        int step = 0;
        foreach (var (definition, key) in new[] { (1, "42"), (2, "AB-1"), (2, "7"), (2, "GONE") })
        {
            db.Execute($"INSERT INTO karu_approval_request(definition_id,record_key,status,model_commit,requested_by,requested_at,trigger_field,trigger_state) VALUES({definition},'{key}','Pending','c1',1,{At},'status','Draft')");
            db.Execute($"INSERT INTO karu_approval_step(request_id,step_no,step_name,rule,status,approver_kind,approver_role) VALUES({++step},1,'Manager','any','Active','Role','Manager')");
            db.Execute($"INSERT INTO karu_approval_assignment(step_id,approver_id,status) VALUES({step},1,'Pending')");
        }

        EntityDef Mapped(string name, string table, string column, string type, KeyType keyType) => new("legacy", name, [],
            storage: new EntityStorage(StorageMode.Mapped, null, KeyGeneration.None, null, SoftDeleteDef.None, DeleteMode.Hard, false, [], null),
            table: table, id: FieldDef.ForMappedId(column, type, keyType));
        var compiler = new PlatformQueryCompiler(KataDialect.Sqlite);
        var query = new ApprovalPendingQuery(1, ["Manager"], [Mapped("Item", "items", "item_id", "integer", KeyType.Int), Mapped("Territory", "territories", "code", "text", KeyType.String)], 1, 20);
        var compiled = compiler.Compile(query);
        Assert.Contains("CAST(\"b\".\"item_id\" AS TEXT) = \"r\".\"record_key\"", compiled.Sql);
        var keys = db.Query(compiled.Sql, compiled.Parameters).Select(row => (string)row.record_key).ToList();
        Assert.Equal(["42", "7", "AB-1"], keys.Order(StringComparer.Ordinal));
        Assert.Equal(3L, db.ExecuteScalar<long>(compiler.Compile(query with { Count = true }).Sql, compiler.Compile(query with { Count = true }).Parameters));
    }
}
