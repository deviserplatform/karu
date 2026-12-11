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

namespace Karu.Data.PostgreSql.Tests;

/// <summary>Platform migration 7 on PostgreSQL (add-record-keys D12): the five record columns become <c>text COLLATE "C"</c> in place, in the
/// current schema and in a platform schema, and the pending-approval <c>EXISTS</c> matches char(n), uuid and bigint keys.</summary>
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

    private sealed class Replacing(IPlatformMigrationProvider inner, PlatformScript replacement) : IPlatformMigrationProvider
    {
        public IReadOnlyList<PlatformScript> Scripts => inner.Scripts.Select(script => script.Version == replacement.Version ? replacement : script).ToArray();
        public string CreateJournal => inner.CreateJournal;
        public string ReadJournal => inner.ReadJournal;
        public string InsertJournal => inner.InsertJournal;
        public DbConnection OpenConnection() => inner.OpenConnection();
        public DbTransaction BeginInitialization(DbConnection connection) => inner.BeginInitialization(connection);
    }

    /// <summary>A test schema, optionally with a platform schema <c>&lt;PgSchema.Name&gt;_karu</c> that is dropped on dispose.</summary>
    private sealed class Env : IDisposable
    {
        private readonly PgSchema _schema = new();
        public Env(bool platformSchema)
        {
            PlatformSchema = platformSchema ? _schema.Name + "_karu" : null;
            Provider = new PostgreSqlProvider(_schema.ConnectionString, PlatformSchema);
        }
        public string? PlatformSchema { get; }
        public string TestSchema => _schema.Name;
        /// <summary>Where the platform tables live.</summary>
        public string Platform => PlatformSchema ?? _schema.Name;
        public PostgreSqlProvider Provider { get; }
        public IPlatformMigrationProvider Migrations => Provider.PlatformMigrations;

        /// <summary>A connection whose unqualified <c>karu_*</c> names resolve in the platform schema (the test schema stays on the path).</summary>
        public DbConnection Open()
        {
            var c = _schema.NewProvider().Connections.Open();
            if (PlatformSchema is not null) c.Execute($"SET search_path TO \"{PlatformSchema}\", \"{_schema.Name}\"");
            return c;
        }

        public void Dispose()
        {
            Provider.Dispose();
            using (var admin = new PostgreSqlProvider(PgSchema.ServerConnectionString))
            using (var c = admin.Connections.Open())
                if (PlatformSchema is not null) c.Execute($"DROP SCHEMA IF EXISTS \"{PlatformSchema}\" CASCADE");
            _schema.Dispose();
        }
    }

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
        $"INSERT INTO karu_command_request(entity_type_id,record_id,command_name,request_key,actor_id,input_hash,created_at) VALUES(1,43,'Catalogue.Publish','gone',1,'{Hash}',{At})",
        "DELETE FROM karu_command_request WHERE request_key='gone'",
    ];

    private static readonly string[] Tables =
    [
        "karu_user", "karu_entity_type", "karu_approval_definition", "karu_approval_request", "karu_approval_step", "karu_approval_assignment",
        "karu_approval_audit", "karu_audit_entry", "karu_audit_change", "karu_notification_definition", "karu_notification_channel",
        "karu_notification", "karu_notification_delivery", "karu_command_request", "karu_platform_migrations",
    ];

    private static string[] Snapshot(DbConnection db, string table) =>
        db.Query($"SELECT * FROM {table} ORDER BY 1").Cast<IDictionary<string, object?>>()
            .Select(row => string.Join("|", row.Select(pair => (pair.Key == "record_id" ? "record_key" : pair.Key == "target_record_id" ? "target_record_key" : pair.Key) + "=" + pair.Value))).ToArray();

    private static void SeedVersion6(Env env, DbConnection db)
    {
        new PlatformMigrationRunner(new Partial(env.Migrations, 6)).Initialize();
        foreach (var sql in Seed) db.Execute(sql);
    }

    /// <summary>The catalog of the platform schema: five text columns under collation C, no <c>record_id</c> in any column, index, constraint or check.</summary>
    private static void AssertKeyedCatalog(Env env, DbConnection db)
    {
        var schema = env.Platform;
        foreach (var (table, column) in new[] { ("karu_approval_request", "record_key"), ("karu_approval_audit", "target_record_key"), ("karu_audit_entry", "record_key"),
                     ("karu_notification", "record_key"), ("karu_command_request", "record_key") })
        {
            var info = db.QuerySingle("SELECT data_type, collation_name FROM information_schema.columns WHERE table_schema=@schema AND table_name=@table AND column_name=@column", new { schema, table, column });
            Assert.Equal(("text", "C"), ((string)info.data_type, (string)info.collation_name));
        }
        Assert.Empty(db.Query<string>("SELECT table_name || '.' || column_name FROM information_schema.columns WHERE table_schema=@schema AND column_name LIKE '%record\\_id'", new { schema }));
        var constraints = db.Query("SELECT conname, pg_get_constraintdef(oid) AS def FROM pg_constraint WHERE connamespace = @schema::regnamespace", new { schema }).ToDictionary(row => (string)row.conname, row => (string)row.def);
        Assert.DoesNotContain(constraints, pair => pair.Key.Contains("record_id") || pair.Value.Contains("record_id"));
        Assert.DoesNotContain("karu_command_request_record_id_check", constraints.Keys);
        Assert.Equal("CHECK ((record_key <> ''::text))", constraints["karu_command_request_record_key_check"]);
        Assert.Contains("CHECK (((target_entity_type_id IS NULL) = (target_record_key IS NULL)))", constraints.Values);
        Assert.Contains("CHECK (((entity_type_id IS NULL) = (record_key IS NULL)))", constraints.Values);
        Assert.Equal("UNIQUE (entity_type_id, record_key, command_name, request_key)", constraints["karu_command_request_entity_type_id_record_key_command_name_key"]);
        var indexes = db.Query("SELECT indexname, indexdef FROM pg_indexes WHERE schemaname=@schema", new { schema }).ToDictionary(row => (string)row.indexname, row => (string)row.indexdef);
        Assert.DoesNotContain(indexes, pair => pair.Value.Contains("record_id"));
        Assert.Contains("(definition_id, record_key) WHERE (status = 'Pending'::text)", indexes["ux_karu_approval_request_pending"]);
        Assert.Contains("UNIQUE", indexes["ux_karu_approval_request_pending"]);
        Assert.Contains("(definition_id, record_key)", indexes["ix_karu_approval_request_record"]);
        Assert.Contains("(entity_type_id, record_key, id)", indexes["ix_karu_audit_entry_record"]);
        Assert.Contains(indexes.Values, def => def.Contains("(entity_type_id, record_key, command_name, request_key)"));
    }

    private static void Rejected(DbConnection db, string sql) => Assert.ThrowsAny<DbException>(() => db.Execute(sql));

    private static void AssertKeyRules(DbConnection db)
    {
        const string request = "INSERT INTO karu_approval_request(definition_id,record_key,status,model_commit,requested_by,requested_at,trigger_field,trigger_state) VALUES(1,'{0}','{1}','c1',1,'2026-01-01 00:00:00.123','status','Draft')";
        foreach (var key in new[] { "7", "0b6d1c52-5f6c-4a42-9a5f-0d2f3a1e4b11", "AB-1" })
        {
            Assert.Equal(1, db.Execute(string.Format(request, key, "Pending")));
            Rejected(db, string.Format(request, key, "Pending"));
            Assert.Equal(1, db.Execute(string.Format(request, key, "Approved")));
        }
        Assert.Equal(1, db.Execute(string.Format(request, "07", "Pending")));
        const string command = "INSERT INTO karu_command_request(entity_type_id,record_key,command_name,request_key,actor_id,input_hash,created_at) VALUES(1,'{0}','Catalogue.Publish','{1}',1,'{2}','2026-01-01 00:00:00.123')";
        Rejected(db, string.Format(command, "", "k9", Hash));
        Assert.Equal(1, db.Execute(string.Format(command, "AB-1", "k9", Hash)));
        Rejected(db, string.Format(command, "AB-1", "k9", Hash));
        Rejected(db, "INSERT INTO karu_notification(definition_id,recipient_id,entity_type_id,record_key,message_key,message_text,created_at) VALUES(1,1,1,NULL,'k','t','2026-01-01 00:00:00.123')");
        Rejected(db, "INSERT INTO karu_notification(definition_id,recipient_id,entity_type_id,record_key,message_key,message_text,created_at) VALUES(1,1,NULL,'5','k','t','2026-01-01 00:00:00.123')");
        Rejected(db, "INSERT INTO karu_approval_audit(request_id,action,actor_kind,target_entity_type_id,target_record_key,request_model_commit,execution_model_commit,occurred_at) VALUES(1,'RecordCreated','System',1,NULL,'c','c','2026-01-01 00:00:00.123')");
        Rejected(db, "INSERT INTO karu_approval_audit(request_id,action,actor_kind,target_entity_type_id,target_record_key,request_model_commit,execution_model_commit,occurred_at) VALUES(1,'RecordCreated','System',NULL,'5','c','c','2026-01-01 00:00:00.123')");
    }

    private static void UpgradeWithRows(bool platformSchema)
    {
        using var env = new Env(platformSchema);
        using var db = env.Open();
        if (platformSchema)
        {
            // A business table in the test schema that the migration must not touch, even though its column is called record_id.
            db.Execute($"CREATE TABLE \"{env.TestSchema}\".business_note (id bigint PRIMARY KEY, record_id bigint NOT NULL, body text)");
            db.Execute($"INSERT INTO \"{env.TestSchema}\".business_note VALUES (1, 42, 'kept')");
        }
        SeedVersion6(env, db);
        Assert.Equal([1, 2, 3, 4, 5, 6], db.Query<int>("SELECT version FROM karu_platform_migrations ORDER BY version"));
        var before = Tables.ToDictionary(table => table, table => Snapshot(db, table));

        new PlatformMigrationRunner(env.Migrations).Initialize();

        Assert.Equal([1, 2, 3, 4, 5, 6, 7], db.Query<int>("SELECT version FROM karu_platform_migrations ORDER BY version"));
        Assert.Equal("0007_record_keys.sql", db.QuerySingle<string>("SELECT name FROM karu_platform_migrations WHERE version=7"));
        foreach (var table in Tables.Where(table => table != "karu_platform_migrations"))
            Assert.Equal(before[table], Snapshot(db, table));
        Assert.Equal("42", db.QuerySingle<string>("SELECT record_key FROM karu_approval_request"));
        Assert.Equal("42", db.QuerySingle<string>("SELECT target_record_key FROM karu_approval_audit"));
        Assert.Equal(["42", "43"], db.Query<string>("SELECT record_key FROM karu_audit_entry ORDER BY id"));
        Assert.Equal("42", db.QuerySingle<string>("SELECT record_key FROM karu_notification"));
        Assert.Equal("42", db.QuerySingle<string>("SELECT record_key FROM karu_command_request"));
        Assert.Equal(1L, db.QuerySingle<long>("SELECT cause_entry_id FROM karu_audit_entry WHERE id=2"));
        AssertKeyedCatalog(env, db);
        if (platformSchema)
        {
            // The journal and the five tables are in the platform schema; the test schema holds only the business table.
            Assert.Equal(7, db.QuerySingle<int>($"SELECT count(*) FROM \"{env.PlatformSchema}\".\"{PlatformNames.PlatformJournal}\""));
            Assert.Equal(["business_note"], db.Query<string>("SELECT table_name FROM information_schema.tables WHERE table_schema=@schema", new { schema = env.TestSchema }));
            var note = db.QuerySingle($"SELECT * FROM \"{env.TestSchema}\".business_note");
            Assert.Equal((1L, 42L, "kept"), ((long)note.id, (long)note.record_id, (string)note.body));
            Assert.Equal("bigint", db.QuerySingle<string>("SELECT data_type FROM information_schema.columns WHERE table_schema=@schema AND table_name='business_note' AND column_name='record_id'", new { schema = env.TestSchema }));
        }
        // The identity sequence goes on where it was: the deleted request leaves id 2 unused.
        Assert.Equal(3L, db.QuerySingle<long>($"INSERT INTO karu_command_request(entity_type_id,record_key,command_name,request_key,actor_id,input_hash,created_at) VALUES(1,'ZZ','Catalogue.Publish','next',1,'{Hash}',{At}) RETURNING id"));
        AssertKeyRules(db);
    }

    [PostgresFact]
    public void Upgrade_from_version_6_with_rows_keeps_every_row_with_key_42() => UpgradeWithRows(false);

    [PostgresFact]
    public void Upgrade_in_a_platform_schema_changes_only_the_platform_tables_and_journals_there() => UpgradeWithRows(true);

    [PostgresFact]
    public void Record_approvals_notification_inbox_and_idempotent_replay_of_record_42_work_after_the_upgrade()
    {
        using var env = new Env(true);
        using (var seed = env.Open()) SeedVersion6(env, seed);
        new PlatformMigrationRunner(env.Migrations).Initialize();
        using var db = env.Provider.Connections.Open();
        using var transaction = db.BeginTransaction();

        var request = Assert.Single(new ApprovalRepository(env.Provider).Requests(db, transaction, definitionId: 1, recordId: 42));
        Assert.Equal((1L, RecordKey.Of(42L), "Pending"), (request.Id, request.RecordId, request.Status));
        Assert.Empty(new ApprovalRepository(env.Provider).Requests(db, transaction, definitionId: 1, recordId: 43));
        Assert.Equal(RecordKey.Of(42L), Assert.Single(new NotificationStore(env.Provider).List(db, transaction, recipientId: 1, page: 1, size: 10)).RecordId);

        var store = new CommandRequestStore(env.Provider);
        var replay = new CommandRequest("Catalogue.Product", 42, "Catalogue.Publish", "k1", 1, Hash);
        Assert.Equal(RequestMatch.Replay, store.Find(db, transaction, replay));
        Assert.Equal(RequestMatch.Reused, store.Find(db, transaction, replay with { InputHash = new string('b', 64) }));
        Assert.Equal(RequestMatch.New, store.Find(db, transaction, replay with { RecordId = 43 }));
        store.Record(db, transaction, replay with { RecordId = 43 }, DateTime.UtcNow);
        Assert.Equal(RequestMatch.Replay, store.Find(db, transaction, replay with { RecordId = 43 }));
    }

    [PostgresFact]
    public void Fresh_database_gets_the_text_key_columns_and_the_same_rules()
    {
        using var env = new Env(false);
        new PlatformMigrationRunner(env.Migrations).Initialize();
        new PlatformMigrationRunner(env.Migrations).Initialize();
        using var db = env.Open();
        Assert.Equal([1, 2, 3, 4, 5, 6, 7], db.Query<int>("SELECT version FROM karu_platform_migrations ORDER BY version"));
        AssertKeyedCatalog(env, db);
        db.Execute($"INSERT INTO karu_user(subject,display_name,first_seen_at,last_seen_at) VALUES('dev:a','A',{At},{At})");
        db.Execute("INSERT INTO karu_entity_type(qualified_name) VALUES('Catalogue.Product')");
        db.Execute("INSERT INTO karu_approval_definition(qualified_name,entity_type_id) VALUES('Catalogue.Review',1)");
        db.Execute($"INSERT INTO karu_approval_request(definition_id,record_key,status,model_commit,requested_by,requested_at,trigger_field,trigger_state) VALUES(1,'1','Approved','c1',1,{At},'status','Draft')");
        AssertKeyRules(db);
    }

    [PostgresFact]
    public void A_failing_script_rolls_every_alteration_back_and_leaves_version_6()
    {
        using var env = new Env(false);
        using var db = env.Open();
        SeedVersion6(env, db);
        var before = Tables.ToDictionary(table => table, table => Snapshot(db, table));
        var real = env.Migrations.Scripts.Single(script => script.Version == 7);
        var broken = real with { Sql = real.Sql + "\nTHIS IS NOT SQL;\n" };

        var error = Assert.Throws<PlatformMigrationException>(() => new PlatformMigrationRunner(new Replacing(env.Migrations, broken)).Initialize());

        Assert.Equal("0007_record_keys.sql", error.ScriptName);
        Assert.Equal([1, 2, 3, 4, 5, 6], db.Query<int>("SELECT version FROM karu_platform_migrations ORDER BY version"));
        Assert.Equal("bigint", db.QuerySingle<string>("SELECT data_type FROM information_schema.columns WHERE table_schema=current_schema() AND table_name='karu_approval_request' AND column_name='record_id'"));
        Assert.Equal(1, db.QuerySingle<int>("SELECT count(*) FROM pg_constraint WHERE conname='karu_command_request_record_id_check' AND connamespace = current_schema()::regnamespace"));
        foreach (var table in Tables.Where(table => table != "karu_platform_migrations"))
            Assert.Equal(before[table], Snapshot(db, table));
        new PlatformMigrationRunner(env.Migrations).Initialize();
        Assert.Equal("42", db.QuerySingle<string>("SELECT record_key FROM karu_approval_request"));
    }

    private static EntityDef Mapped(string name, string table, string column, string type, KeyType keyType) => new("legacy", name, [],
        storage: new EntityStorage(StorageMode.Mapped, null, KeyGeneration.None, null, SoftDeleteDef.None, DeleteMode.Hard, false, [], null),
        table: table, id: FieldDef.ForMappedId(column, type, keyType));

    [PostgresFact]
    public void A_pending_approval_on_a_char_5_keyed_entity_is_listed_and_uuid_and_bigint_targets_match_too()
    {
        using var env = new Env(false);
        new PlatformMigrationRunner(env.Migrations).Initialize();
        using var db = env.Open();
        db.Execute($"INSERT INTO karu_user(subject,display_name,first_seen_at,last_seen_at) VALUES('dev:a','A',{At},{At})");
        db.Execute("INSERT INTO karu_entity_type(qualified_name) VALUES('Legacy.Territory'),('Legacy.Gadget'),('Legacy.Item')");
        db.Execute("INSERT INTO karu_approval_definition(qualified_name,entity_type_id) VALUES('Legacy.TerritoryReview',1),('Legacy.GadgetReview',2),('Legacy.ItemReview',3)");
        // The char(5) column pads 'AB1' to 'AB1  '; the stored key is the trimmed canonical text.
        db.Execute("CREATE TABLE territories (code char(5) PRIMARY KEY, label text); INSERT INTO territories VALUES ('AB1', 'x'), ('LONG5', 'y')");
        db.Execute("CREATE TABLE gadgets (id uuid PRIMARY KEY, label text); INSERT INTO gadgets VALUES ('0B6D1C52-5F6C-4A42-9A5F-0D2F3A1E4B11', 'z')");
        db.Execute("CREATE TABLE items (item_id bigint PRIMARY KEY, label text); INSERT INTO items VALUES (42, 'w')");
        var step = 0;
        foreach (var (definition, key) in new[] { (1, "AB1"), (1, "LONG5"), (1, "ZZ9"), (2, "0b6d1c52-5f6c-4a42-9a5f-0d2f3a1e4b11"), (2, "0b6d1c52-5f6c-4a42-9a5f-000000000000"), (3, "42"), (3, "43") })
        {
            db.Execute($"INSERT INTO karu_approval_request(definition_id,record_key,status,model_commit,requested_by,requested_at,trigger_field,trigger_state) VALUES({definition},'{key}','Pending','c1',1,{At},'status','Draft')");
            db.Execute($"INSERT INTO karu_approval_step(request_id,step_no,step_name,rule,status,approver_kind,approver_role) VALUES({++step},1,'Manager','any','Active','Role','Manager')");
            db.Execute($"INSERT INTO karu_approval_assignment(step_id,approver_id,status) VALUES({step},1,'Pending')");
        }

        var query = new ApprovalPendingQuery(1, ["Manager"],
            [Mapped("Territory", "territories", "code", "char(5)", KeyType.String), Mapped("Gadget", "gadgets", "id", "uuid", KeyType.Uuid), Mapped("Item", "items", "item_id", "bigint", KeyType.Int)], 1, 20);
        var compiler = env.Provider.QueryCompiler;
        var data = compiler.Compile(query);
        Assert.Contains("CAST(\"b\".\"code\" AS text) COLLATE \"C\" = \"r\".\"record_key\"", data.Sql);
        Assert.Contains("CAST(\"b\".\"id\" AS text) COLLATE \"C\" = \"r\".\"record_key\"", data.Sql);
        Assert.Contains("CAST(\"b\".\"item_id\" AS text) COLLATE \"C\" = \"r\".\"record_key\"", data.Sql);

        var listed = db.Query(data.Sql, data.Parameters).Select(row => (string)row.record_key).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(["0b6d1c52-5f6c-4a42-9a5f-0d2f3a1e4b11", "42", "AB1", "LONG5"], listed);
        var count = compiler.Compile(query with { Count = true });
        Assert.Equal(4L, db.ExecuteScalar<long>(count.Sql, count.Parameters));
    }
}
