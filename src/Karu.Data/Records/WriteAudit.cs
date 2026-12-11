using System.Text.Json;
using Dapper;
using Karu.Data.Platform;
using Karu.Data.Audit;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Data.Records;

/// <summary>A child written by a root's save, to be audited after the root's own entry (its cause).</summary>
internal sealed record ChildAudit(EntityDef Entity, RecordKey Id, string Action, IReadOnlyList<AuditChange> Changes);

/// <summary>
/// The audit side of the write cores (add-conditions-audit-row-filter D11): builds the changed fields of a write in the
/// API's JSON text form and appends entries through <see cref="AuditTrailWriter"/> in the scope's transaction. Active
/// only when the pipeline has a writer (the runtime platform context) and the scope knows the running model commit;
/// standalone services keep today's behaviour and need no platform tables.
/// </summary>
internal sealed class WriteAudit(SavePipeline pipeline)
{
    /// <summary>True when writes in <paramref name="scope"/> are audited.</summary>
    public bool On(SaveScope scope) => pipeline.Audit is not null && !string.IsNullOrEmpty(scope.ModelCommit);

    /// <summary>The recorded fields of <paramref name="entity"/> in field order, value fields per part
    /// (<c>billing.city</c>): never the id, <c>deletedAt</c>, the owner field or a computed field that is not stored.</summary>
    private static IEnumerable<(string Name, FieldDef Def, string Key, FieldDef? Whole)> Columns(EntityDef entity)
    {
        foreach (var field in entity.Fields)
        {
            if (field.IsPlatform || field == entity.OwnerField) continue;
            if (field.Type == FieldType.Value)
            {
                foreach (var part in field.Parts) yield return ($"{field.Name}.{part.Name}", part, field.StorageName(part), field);
            }
            else if (field.HasColumn) yield return (field.Name, field, field.Name, null);
        }
    }

    /// <summary>A create records every stored field that has a value.</summary>
    public List<AuditChange> ForCreate(EntityDef entity, IReadOnlyDictionary<string, object?> stored)
    {
        var changes = new List<AuditChange>();
        foreach (var (name, def, key, _) in Columns(entity))
            if (stored.TryGetValue(key, out var value) && New(def, value) is { } text) changes.Add(new AuditChange(name, null, text));
        return changes;
    }

    /// <summary>An update or command records the written fields (<paramref name="stored"/>, storage form) whose value
    /// differs from the record <paramref name="before"/> the write (null: no record, so the written fields are the changes).</summary>
    public List<AuditChange> ForChange(EntityDef entity, IReadOnlyDictionary<string, object?>? before, IReadOnlyDictionary<string, object?> stored)
    {
        var changes = new List<AuditChange>();
        foreach (var (name, def, key, whole) in Columns(entity))
        {
            if (!stored.TryGetValue(key, out var value)) continue;
            var now = New(def, value);
            var was = Old(def, whole, before);
            if (was != now) changes.Add(new AuditChange(name, was, now));
        }
        return changes;
    }

    private string? New(FieldDef def, object? stored) => Text(def, pipeline.Dialect.Values.FromDb(def, stored));

    private static string? Old(FieldDef def, FieldDef? whole, IReadOnlyDictionary<string, object?>? before)
    {
        if (before is null) return null;
        if (whole is null) return before.TryGetValue(def.Name, out var value) ? Text(def, value) : null;
        return before.TryGetValue(whole.Name, out var parts) && parts is IReadOnlyDictionary<string, object?> p && p.TryGetValue(def.Name, out var part)
            ? Text(def, part) : null;
    }

    /// <summary>The API JSON text of a value (<c>"Active"</c>, <c>"1299.00"</c>, <c>42</c>, <c>true</c>, a reference as
    /// its id); null for empty.</summary>
    private static string? Text(FieldDef def, object? value)
    {
        if (value is null) return null;
        object? json = def.Type == FieldType.Ref
            ? value is RefValue r ? KeyValues.ToJson(r.Id) : KeyValues.ToJson(KeyValues.KeyOf(KeyValues.KeyTypeOf(def)!.Value, value))
            : RecordJson.Format(def, value);
        return json is null ? null : JsonSerializer.Serialize(json);
    }

    /// <summary>Appends one entry (actor, time and commit from the scope) and returns its id. The actor (audit-trail
    /// spec, Actors): <c>System</c> with the initiating user for a platform-run approval completion and the writes of its
    /// subscribers (a trusted scope carrying an approval request), and <c>System</c> without a user for a command run by a
    /// scheduled job and its subscribers' writes (a trusted scope carrying a job); otherwise <c>User</c> for a persisted initiating user,
    /// also in subscriber writes, else <c>Unidentified</c>.</summary>
    public long Append(SaveScope scope, EntityDef entity, RecordKey id, string action, string? command, IReadOnlyList<AuditChange> changes, long? cause)
    {
        var (kind, actor) = scope.PlatformOrigin is { AuditCorrelation: not null } or { Job: not null }
            ? (AuditActorKinds.System, scope.InitiatingActor?.Id)
            : scope.InitiatingActor is { } user ? (AuditActorKinds.User, (long?)user.Id) : (AuditActorKinds.Unidentified, null);
        return pipeline.Audit!.Append(scope.Connection, scope.Transaction,
            new AuditEntry(entity.QualifiedName, id, action, command, kind, actor, cause, scope.ModelCommit!, pipeline.Now()), changes);
    }

    /// <summary>The entry of the root write, then one entry per child it wrote, caused by the root's. Null when audit is off.</summary>
    public long? Record(SaveScope scope, EntityDef entity, RecordKey id, string action, string? command,
        Func<List<AuditChange>> changes, IReadOnlyList<ChildAudit>? children)
    {
        if (!On(scope)) return null;
        var entry = Append(scope, entity, id, action, command, changes(), scope.CauseEntryId);
        if (scope.Depth > 0 && scope.CauseEntryId is null) scope.Request.PendingAuditCauses.Add(entry);
        if (scope.Depth == 0)
        {
            foreach (var nested in scope.Request.PendingAuditCauses)
            {
                var sql = pipeline.Dialect.QueryCompiler.Compile(new PlatformUpdate(PlatformTable.AuditEntry,
                    new Dictionary<PlatformColumn, object?> { [PlatformColumn.CauseEntryId] = entry }, [(PlatformColumn.Id, nested), (PlatformColumn.CauseEntryId, null)]));
                scope.Connection.Execute(sql.Sql, new DynamicParameters(sql.Parameters), scope.Transaction);
            }
            scope.Request.PendingAuditCauses.Clear();
        }
        if (children is not null)
            foreach (var child in children) Append(scope, child.Entity, child.Id, child.Action, null, child.Changes, entry);
        return entry;
    }
}
