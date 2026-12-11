using Karu.Extensions.Sdk;
using System.Data.Common;
using Dapper;
using Karu.Data.Audit;
using Xunit;

namespace Karu.Data.Sqlite.Tests;

public sealed class AuditWriterTests
{
    private static readonly DateTime Now = new(2026, 11, 10, 8, 30, 15, 678, DateTimeKind.Utc);
    private const long BigRecord = 9223372036854770000L;

    private static AuditEntry Entry(ApprovalRepositoryFixture db, string action = "Created", string? command = null) =>
        new("Catalogue.Product", 12, action, command, "User", db.UserId, null, "commit-1", Now.AddTicks(9999));

    private static int Count(DbConnection c, string table) => c.QuerySingle<int>($"SELECT count(*) FROM {table}");

    [Fact]
    public void Append_and_read_round_trip_ids_times_values_nulls_and_causes()
    {
        using var db = new ApprovalRepositoryFixture();
        using var connection = db.Open();
        var writer = new AuditTrailWriter(db.Provider);
        using var tx = connection.BeginTransaction();
        var root = writer.Append(connection, tx, Entry(db, "Command", "Catalogue.RepriceProduct") with { RecordId = BigRecord },
            [new("price", "\"500.00\"", "\"450.00\""), new("billing.city", null, "\"Oslo\""), new("note", "\"x\"", null), new("name", null, null)]);
        var system = writer.Append(connection, tx, Entry(db, "Created") with { RecordId = BigRecord, ActorKind = "System", ActorId = null, CauseEntryId = root }, []);
        var anonymous = writer.Append(connection, tx, Entry(db, "Deleted") with { RecordId = BigRecord, ActorKind = "Unidentified", ActorId = null, Command = null }, []);
        var stored = writer.ReadForRecord(connection, tx, "Catalogue.Product", BigRecord);
        Assert.Equal([root, system, anonymous], stored.Select(r => r.Id));
        Assert.True(root > 0);
        var first = stored[0];
        Assert.Equal(RecordKey.Of(BigRecord), first.Entry.RecordId);
        Assert.Equal("Command", first.Entry.Action);
        Assert.Equal("Catalogue.RepriceProduct", first.Entry.Command);
        Assert.Equal("User", first.Entry.ActorKind);
        Assert.Equal(db.UserId, first.Entry.ActorId);
        Assert.Equal("commit-1", first.Entry.ModelCommit);
        Assert.Equal(Now, first.Entry.OccurredAt);
        Assert.Equal(DateTimeKind.Utc, first.Entry.OccurredAt.Kind);
        Assert.Equal(new AuditChange[] { new("price", "\"500.00\"", "\"450.00\""), new("billing.city", null, "\"Oslo\""), new("note", "\"x\"", null), new("name", null, null) }, first.Changes);
        Assert.Equal(root, stored[1].Entry.CauseEntryId);
        Assert.Equal("System", stored[1].Entry.ActorKind);
        Assert.Null(stored[1].Entry.ActorId);
        Assert.Null(stored[1].Entry.Command);
        Assert.Empty(stored[1].Changes);
        Assert.Equal("Unidentified", stored[2].Entry.ActorKind);
        Assert.Empty(writer.ReadForRecord(connection, tx, "Catalogue.Product", 13));
        // A transaction-less read sees nothing until the caller commits, then everything.
        tx.Commit();
        Assert.Equal(3, writer.ReadForRecord(connection, null, "Catalogue.Product", BigRecord).Count);
    }

    [Fact]
    public void Arguments_are_refused_before_any_sql_mirroring_the_approval_writer()
    {
        using var db = new ApprovalRepositoryFixture();
        using var connection = db.Open();
        var writer = new AuditTrailWriter(db.Provider);
        using var tx = connection.BeginTransaction();
        var good = Entry(db);
        AuditEntry[] bad =
        [
            good with { Action = "Purged" }, good with { Action = "created" }, good with { Action = "" },
            good with { Action = "Command", Command = null }, good with { Action = "Command", Command = "" }, good with { Command = "" },
            good with { ActorKind = "Robot" }, good with { ActorKind = "user" },
            good with { ActorKind = "User", ActorId = null }, good with { ActorKind = "Unidentified" },
            good with { Entity = "" }, good with { RecordId = null! }, good with { ActorId = 0 }, good with { CauseEntryId = 0 },
            good with { ModelCommit = "" }, good with { OccurredAt = DateTime.SpecifyKind(Now, DateTimeKind.Unspecified) },
            good with { OccurredAt = DateTime.SpecifyKind(Now, DateTimeKind.Local) }
        ];
        foreach (var entry in bad) Assert.Throws<ArgumentException>(() => writer.Append(connection, tx, entry, []));
        Assert.Throws<ArgumentNullException>(() => writer.Append(connection, tx, null!, []));
        Assert.Throws<ArgumentNullException>(() => writer.Append(connection, tx, good, null!));
        Assert.Throws<ArgumentException>(() => writer.Append(connection, tx, good, [new("a", null, null), new("a", "1", "2")]));
        Assert.Throws<ArgumentException>(() => writer.Append(connection, tx, good, [new("", null, null)]));
        Assert.Throws<ArgumentException>(() => writer.Append(connection, tx, good, [null!]));
        using var other = db.Open();
        Assert.Throws<ArgumentException>(() => writer.Append(other, tx, good, []));
        Assert.Throws<ArgumentNullException>(() => writer.Append(connection, null!, good, []));
        Assert.Equal(0, Count(connection, "karu_audit_entry") + Count(connection, "karu_audit_change"));
    }

    [Fact]
    public void Unknown_entity_type_is_an_error_and_nothing_is_written()
    {
        using var db = new ApprovalRepositoryFixture();
        using var connection = db.Open();
        var writer = new AuditTrailWriter(db.Provider);
        using var tx = connection.BeginTransaction();
        var error = Assert.Throws<InvalidOperationException>(() => writer.Append(connection, tx, Entry(db) with { Entity = "Catalogue.Missing" }, [new("a", null, "1")]));
        Assert.Contains("Catalogue.Missing", error.Message);
        Assert.Throws<InvalidOperationException>(() => writer.ReadForRecord(connection, tx, "Catalogue.Missing", 1));
        Assert.Throws<InvalidOperationException>(() => writer.ReadForRecord(connection, tx, "catalogue.product", 1));
        Assert.Equal(0, Count(connection, "karu_audit_entry"));
    }

    [Fact]
    public void Writer_never_commits_and_never_opens_a_connection()
    {
        using var db = new ApprovalRepositoryFixture();
        using var connection = db.Open();
        var writer = new AuditTrailWriter(db.Provider);
        using (var tx = connection.BeginTransaction())
        {
            writer.Append(connection, tx, Entry(db), [new("name", null, "\"Lamp\"")]);
            Assert.Equal(1, Count(connection, "karu_audit_change"));
            tx.Rollback();
        }
        Assert.Equal(0, Count(connection, "karu_audit_entry"));
        Assert.Equal(0, Count(connection, "karu_audit_change"));
        // The only collaborator is the dialect provider; the public surface has no connection, commit, update or delete member.
        Assert.Equal([typeof(Karu.Data.Dialect.IDialectProvider)], typeof(AuditTrailWriter).GetConstructors().Single().GetParameters().Select(p => p.ParameterType));
        Assert.Equal(["Append", "ReadForRecord"], typeof(AuditTrailWriter).GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly).Select(m => m.Name).Order());
        // A failing insert leaves the transaction owner to roll back: the writer surfaces the database error.
        using var failing = connection.BeginTransaction();
        Assert.ThrowsAny<DbException>(() => writer.Append(connection, failing, Entry(db) with { CauseEntryId = 987654321 }, []));
        failing.Rollback();
    }

    [Fact]
    public void Entry_and_change_records_have_the_documented_shape()
    {
        Assert.Equal(["Entity", "RecordId", "Action", "Command", "ActorKind", "ActorId", "CauseEntryId", "ModelCommit", "OccurredAt"], typeof(AuditEntry).GetProperties().Select(p => p.Name));
        Assert.Equal(["Field", "OldValue", "NewValue"], typeof(AuditChange).GetProperties().Select(p => p.Name));
        Assert.Equal(["Id", "Entry", "Changes"], typeof(AuditRecord).GetProperties().Select(p => p.Name));
    }

    [Fact]
    public void Tables_enforce_the_closed_sets_pairings_uniqueness_and_erasure_checks()
    {
        using var db = new ApprovalRepositoryFixture();
        using var c = db.Open();
        const string time = "'2026-01-01 00:00:00.123'";
        string Insert(string action, string? command, string kind, string? actor) =>
            $"INSERT INTO karu_audit_entry(entity_type_id,record_key,action,command_name,actor_kind,actor_id,model_commit,occurred_at) VALUES({db.EntityId},'1','{action}',{(command is null ? "NULL" : "'" + command + "'")},'{kind}',{actor ?? "NULL"},'c',{time})";
        Assert.ThrowsAny<DbException>(() => c.Execute(Insert("Purged", null, "System", null)));
        Assert.ThrowsAny<DbException>(() => c.Execute(Insert("Created", null, "Robot", null)));
        Assert.ThrowsAny<DbException>(() => c.Execute(Insert("Created", null, "User", null)));
        Assert.ThrowsAny<DbException>(() => c.Execute(Insert("Created", null, "Unidentified", db.UserId.ToString())));
        Assert.ThrowsAny<DbException>(() => c.Execute(Insert("Command", null, "System", null)));
        Assert.ThrowsAny<DbException>(() => c.Execute($"INSERT INTO karu_audit_entry(entity_type_id,record_key,action,actor_kind,model_commit,occurred_at) VALUES(99999,'1','Created','System','c',{time})"));
        Assert.ThrowsAny<DbException>(() => c.Execute($"INSERT INTO karu_audit_entry(entity_type_id,record_key,action,actor_kind,actor_id,model_commit,occurred_at) VALUES({db.EntityId},'1','Created','User',99999,'c',{time})"));
        Assert.Equal(0, Count(c, "karu_audit_entry"));
        c.Execute(Insert("Created", null, "User", db.UserId.ToString()));
        c.Execute(Insert("Command", "Catalogue.Do", "System", db.UserId.ToString()));
        c.Execute(Insert("Deleted", null, "Unidentified", null));
        Assert.Equal(3, Count(c, "karu_audit_entry"));
        Assert.ThrowsAny<DbException>(() => c.Execute($"UPDATE karu_audit_entry SET cause_entry_id=99999 WHERE id=(SELECT min(id) FROM karu_audit_entry)"));
        var entry = c.QuerySingle<long>("SELECT min(id) FROM karu_audit_entry");
        c.Execute($"INSERT INTO karu_audit_change(entry_id,field_name,old_value,new_value) VALUES({entry},'name','a','b')");
        Assert.ThrowsAny<DbException>(() => c.Execute($"INSERT INTO karu_audit_change(entry_id,field_name) VALUES({entry},'name')"));
        c.Execute($"INSERT INTO karu_audit_change(entry_id,field_name) VALUES({entry},'Name')"); // names are case-sensitive
        Assert.ThrowsAny<DbException>(() => c.Execute("INSERT INTO karu_audit_change(entry_id,field_name) VALUES(99999,'x')"));
        Assert.ThrowsAny<DbException>(() => c.Execute($"INSERT INTO karu_audit_change(entry_id,field_name,old_value,erased_at) VALUES({entry},'e1','a',{time})"));
        Assert.ThrowsAny<DbException>(() => c.Execute($"INSERT INTO karu_audit_change(entry_id,field_name,new_value,erased_at) VALUES({entry},'e2','b',{time})"));
        c.Execute($"INSERT INTO karu_audit_change(entry_id,field_name,erased_at) VALUES({entry},'e3',{time})");
        Assert.Equal(3, Count(c, "karu_audit_change"));
    }

    [Fact]
    public void Blanking_the_values_of_a_record_leaves_none_of_them_in_the_audit_tables()
    {
        using var db = new ApprovalRepositoryFixture();
        using var c = db.Open();
        var writer = new AuditTrailWriter(db.Provider);
        using (var tx = c.BeginTransaction())
        {
            var created = writer.Append(c, tx, Entry(db) with { Entity = "Catalogue.Product", RecordId = 4 }, [new("email", null, "\"ana@example.com\""), new("name", null, "\"Ana\"")]);
            writer.Append(c, tx, Entry(db, "Updated") with { RecordId = 4, CauseEntryId = created }, [new("email", "\"ana@example.com\"", "\"ana@corp.example.com\"")]);
            tx.Commit();
        }
        Assert.Equal(2, c.QuerySingle<int>("SELECT count(*) FROM karu_audit_change WHERE old_value LIKE '%ana@example.com%' OR new_value LIKE '%ana@example.com%'"));
        c.Execute("UPDATE karu_audit_change SET old_value=NULL,new_value=NULL,erased_at='2026-02-01 00:00:00.000' WHERE entry_id IN (SELECT id FROM karu_audit_entry WHERE record_key='4')");
        var texts = c.Query("SELECT command_name AS a, action AS b, actor_kind AS d, model_commit AS e FROM karu_audit_entry").Select(r => string.Join('|', ((IDictionary<string, object?>)r).Values))
            .Concat(c.Query("SELECT field_name AS a, old_value AS b, new_value AS d FROM karu_audit_change").Select(r => string.Join('|', ((IDictionary<string, object?>)r).Values)));
        Assert.DoesNotContain(texts, text => text.Contains("ana@", StringComparison.Ordinal) || text.Contains("Ana", StringComparison.Ordinal));
        var stored = writer.ReadForRecord(c, null, "Catalogue.Product", 4);
        Assert.Equal(2, stored.Count);
        Assert.Equal(["email", "name"], stored[0].Changes.Select(x => x.Field));
        Assert.All(stored.SelectMany(s => s.Changes), x => { Assert.Null(x.OldValue); Assert.Null(x.NewValue); });
    }

    [Fact]
    public void Platform_tables_doc_names_every_audit_column_and_actor_kind()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) dir = dir.Parent;
        var doc = File.ReadAllText(Path.Combine(dir!.FullName, "docs", "design", "platform-tables.md"));
        var start = doc.IndexOf("## Audit trail", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var section = doc[start..doc.IndexOf("\n## Notifications", start, StringComparison.Ordinal)];
        string[] names =
        [
            "karu_audit_entry", "karu_audit_change", "id", "entity_type_id", "record_key", "action", "command_name", "actor_kind", "actor_id",
            "cause_entry_id", "model_commit", "occurred_at", "entry_id", "field_name", "old_value", "new_value", "erased_at",
            "Created", "Updated", "Deleted", "Command", "User", "System", "Unidentified"
        ];
        foreach (var name in names) Assert.Contains($"`{name}`", section);
        Assert.Contains("Erasure-ready", section);
        Assert.Contains("karu_audit_entry", doc[..start]); // the ER diagram
    }
}
