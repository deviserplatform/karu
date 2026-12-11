using System.Data.Common;
using Dapper;
using Karu.Data.Approvals;
using Karu.Data.Dialect;
using Karu.Data.Platform;
using Karu.Extensions.Sdk;
using C = Karu.Data.Platform.PlatformColumn;
using T = Karu.Data.Platform.PlatformTable;
using static Karu.Data.Approvals.ApprovalStorage;

namespace Karu.Data.Audit;

/// <summary>Closed set of audit entry actions (the CHECK of <c>karu_audit_entry.action</c>).</summary>
public static class AuditActions
{
    public const string Created = "Created";
    public const string Updated = "Updated";
    public const string Deleted = "Deleted";
    public const string Command = "Command";
}

/// <summary>Closed set of audit actor kinds (the CHECK of <c>karu_audit_entry.actor_kind</c>).</summary>
public static class AuditActorKinds
{
    public const string User = "User";
    public const string System = "System";
    public const string Unidentified = "Unidentified";
}

/// <summary>One audited write of one record. <c>Entity</c> is the qualified entity name registered in <c>karu_entity_type</c>;
/// <c>Command</c> is the qualified command name snapshot (required for <c>Command</c>); <c>OccurredAt</c> must be UTC.</summary>
public sealed record AuditEntry(string Entity, RecordKey RecordId, string Action, string? Command, string ActorKind, long? ActorId,
    long? CauseEntryId, string ModelCommit, DateTime OccurredAt);

/// <summary>One changed field; values are the API JSON text (null for empty). Field names of value objects are per part (<c>billing.city</c>).</summary>
public sealed record AuditChange(string Field, string? OldValue, string? NewValue);

/// <summary>An entry read back with its changes in insertion order.</summary>
public sealed record AuditRecord(long Id, AuditEntry Entry, IReadOnlyList<AuditChange> Changes);

/// <summary>Append-only audit trail in the caller's transaction. Never commits, never opens a connection, no update or
/// delete (erasure is a later change). Any failure propagates so the scope owner rolls the whole write back.</summary>
public sealed class AuditTrailWriter(IDialectProvider provider)
{
    private static readonly IReadOnlySet<string> Actions = new HashSet<string>(StringComparer.Ordinal)
    { AuditActions.Created, AuditActions.Updated, AuditActions.Deleted, AuditActions.Command };

    /// <summary>Appends one entry and its changes; returns the entry id. Throws <see cref="ArgumentException"/> for a bad
    /// argument (checked before any SQL) and <see cref="InvalidOperationException"/> when the entity type is not registered.</summary>
    public long Append(DbConnection connection, DbTransaction transaction, AuditEntry entry, IReadOnlyList<AuditChange> changes)
    {
        CheckScope(connection, transaction);
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(changes);
        if (string.IsNullOrEmpty(entry.Entity)) throw new ArgumentException("Audit entity is required.", nameof(entry));
        if (entry.RecordId is null) throw new ArgumentException("Audit record key is required.", nameof(entry));
        if (!Actions.Contains(entry.Action)) throw new ArgumentException("Unknown audit action.", nameof(entry));
        if (entry.Action == AuditActions.Command && string.IsNullOrEmpty(entry.Command))
            throw new ArgumentException("Command audit entries require a command name.", nameof(entry));
        if (entry.Command is { Length: 0 }) throw new ArgumentException("Audit command name must not be empty.", nameof(entry));
        switch (entry.ActorKind)
        {
            case AuditActorKinds.User when entry.ActorId is null:
                throw new ArgumentException("User audit entries require an actor.", nameof(entry));
            case AuditActorKinds.Unidentified when entry.ActorId is not null:
                throw new ArgumentException("Unidentified audit entries must not carry an actor.", nameof(entry));
            case AuditActorKinds.User or AuditActorKinds.System or AuditActorKinds.Unidentified:
                break;
            default:
                throw new ArgumentException("Actor kind must be User, System or Unidentified.", nameof(entry));
        }
        if (entry.ActorId is < 1 || entry.CauseEntryId is < 1) throw new ArgumentException("Audit ids must be positive.", nameof(entry));
        if (string.IsNullOrEmpty(entry.ModelCommit)) throw new ArgumentException("Audit model commit is required.", nameof(entry));
        var occurredAt = Timestamp(provider, entry.OccurredAt);
        var fields = new HashSet<string>(StringComparer.Ordinal);
        foreach (var change in changes)
        {
            if (change is null) throw new ArgumentException("Audit changes must not contain null.", nameof(changes));
            if (string.IsNullOrEmpty(change.Field)) throw new ArgumentException("Audit change field is required.", nameof(changes));
            if (!fields.Add(change.Field)) throw new ArgumentException("Audit change fields must be unique per entry.", nameof(changes));
        }

        var entityTypeId = ResolveEntityType(connection, transaction, entry.Entity);
        var entryId = Insert(provider, connection, transaction, T.AuditEntry, new Dictionary<string, object?>
        {
            ["entity_type_id"] = entityTypeId, ["record_key"] = ApprovalStorage.KeyText(entry.RecordId), ["action"] = entry.Action,
            ["command_name"] = entry.Command, ["actor_kind"] = entry.ActorKind, ["actor_id"] = entry.ActorId,
            ["cause_entry_id"] = entry.CauseEntryId, ["model_commit"] = entry.ModelCommit, ["occurred_at"] = occurredAt
        });
        foreach (var change in changes)
            Insert(provider, connection, transaction, T.AuditChange, new Dictionary<string, object?>
            {
                ["entry_id"] = entryId, ["field_name"] = change.Field, ["old_value"] = change.OldValue, ["new_value"] = change.NewValue
            });
        return entryId;
    }

    /// <summary>Entries of one record oldest first (by id), each with its changes in insertion order. Throws
    /// <see cref="InvalidOperationException"/> when the entity type is not registered.</summary>
    public IReadOnlyList<AuditRecord> ReadForRecord(DbConnection connection, DbTransaction? transaction, string entity, RecordKey recordId)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (transaction is not null) CheckScope(connection, transaction);
        if (string.IsNullOrEmpty(entity)) throw new ArgumentException("Audit entity is required.", nameof(entity));
        var entityTypeId = ResolveEntityType(connection, transaction, entity);
        var entries = Query(connection, transaction, new PlatformQuery(T.AuditEntry, PlatformSchema.ColumnsFor(T.AuditEntry), null, null,
            [(C.Id, false)], null, [(C.EntityTypeId, entityTypeId), (C.RecordId, ApprovalStorage.KeyText(recordId))]));
        var result = new List<AuditRecord>(entries.Count);
        foreach (var row in entries)
        {
            var id = Id(row);
            var changes = Query(connection, transaction, new PlatformQuery(T.AuditChange, PlatformSchema.ColumnsFor(T.AuditChange), C.EntryId, id, [(C.Id, false)]))
                .Select(change => new AuditChange(Text(change, "field_name"), change["old_value"] as string, change["new_value"] as string)).ToArray();
            result.Add(new AuditRecord(id, new AuditEntry(entity, recordId, Text(row, "action"), row["command_name"] as string,
                Text(row, "actor_kind"), Optional(row, "actor_id"), Optional(row, "cause_entry_id"), Text(row, "model_commit"), Utc(row["occurred_at"]!)),
                Array.AsReadOnly(changes)));
        }
        return Array.AsReadOnly(result.ToArray());
    }

    private long ResolveEntityType(DbConnection connection, DbTransaction? transaction, string entity)
    {
        var rows = Query(connection, transaction, new PlatformQuery(T.EntityType, [C.Id], C.QualifiedName, entity, null, 1));
        return rows.Count == 1 ? Id(rows[0]) : throw new InvalidOperationException($"Audit entity type '{entity}' is not registered.");
    }

    private IReadOnlyList<IDictionary<string, object?>> Query(DbConnection connection, DbTransaction? transaction, PlatformQuery query)
    {
        var sql = provider.QueryCompiler.Compile(query);
        return connection.Query(sql.Sql, sql.Parameters, transaction).Cast<IDictionary<string, object?>>().ToArray();
    }

    private static long? Optional(IDictionary<string, object?> row, string column) => row[column] is null ? null : Id(row, column);
}
