using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using Karu.Data.Approvals;
using Karu.Data.Audit;
using Karu.Data.Dialect;
using Karu.Data.Events;
using Karu.Data.Platform;
using Karu.Data.Query;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using SdkKind = Karu.Extensions.Sdk.ContractKind;

namespace Karu.Data.Records;

/// <summary>
/// The four write cores (add-handlers-and-events D7), shared by <see cref="RecordService"/>, <c>CommandService</c>
/// and nested writes: the pipeline of add-extension-sdk D8 (validation, live and availability checks, references, the
/// proposed record, stored calculations, rules, the write) inside a caller-owned <see cref="SaveScope"/>.
/// <para>A core never commits, rolls back or performs response read-back; the scope's owner does. Each write statement maps a unique
/// violation to a <c>unique</c> error and the core returns at once, touching the connection no more (PostgreSQL aborts
/// the transaction on it), so a rollback is the only next statement. Other database errors and
/// <see cref="ExtensionFailedException"/> propagate.</para>
/// </summary>
/// <param name="time">The clock of <c>$now</c> in <c>sets</c>; <see cref="TimeProvider.System"/> when null.</param>
internal sealed class SavePipeline(IDialectProvider dialect, AppModel model, IExtensionInvoker? extensions = null, TimeProvider? time = null)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public AppModel Model => model;

    internal ApprovalAuditWriter? ApprovalAudit { get; set; }

    /// <summary>The audit trail of every write (add-conditions-audit-row-filter D11); null disables it (standalone
    /// services without the runtime platform context, D1.10). Set by <see cref="ApprovalRuntimeContext"/>.</summary>
    internal AuditTrailWriter? Audit { get; set; }

    /// <summary>The notification service (add-notifications D6); null disables notifications (standalone services without the
    /// runtime platform context). Set by <see cref="ApprovalRuntimeContext"/>.</summary>
    internal Karu.Data.Notifications.NotificationService? Notifications { get; set; }

    internal WriteAudit Audits => _audits ??= new WriteAudit(this);
    private WriteAudit? _audits;

    /// <summary>The pipeline clock truncated to milliseconds, UTC (the time of an audit entry).</summary>
    internal DateTime Now()
    {
        var ticks = _time.GetUtcNow().UtcDateTime.Ticks;
        return new DateTime(ticks - ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);
    }
    internal ApprovalStateHooks? ApprovalHooks { get; set; }
    internal PlatformUserStore? ApprovalUsers { get; set; }
    internal IApproverDirectory? ApproverDirectory { get; set; }

    public IDialectProvider Dialect => dialect;

    /// <summary>The invoker of calculations and rules (and, later, handlers and subscribers); null when none.</summary>
    public IExtensionInvoker? Extensions => extensions;

    public RecordCalculations Calculations { get; } = new(extensions, model);

    public RecordRules Rules { get; } = new(extensions);

    public RecordReader Reader { get; } = new(dialect, model);

    /// <summary>The reads of snapshot values (add-reference-snapshot D3).</summary>
    internal SnapshotReader Snapshots { get; } = new(dialect, model);

    /// <summary>Child collections inside the root's save (add-children-and-value-objects D5, D6).</summary>
    internal AggregateWriter Aggregates => _aggregates ??= new AggregateWriter(this);
    private AggregateWriter? _aggregates;

    /// <summary>The collection action of a custom command (add-collection-commands D5).</summary>
    internal CollectionActionStep CollectionActions => _collectionActions ??= new CollectionActionStep(this);
    private CollectionActionStep? _collectionActions;

    /// <summary>D7 step 6: the event dispatcher (D8), with the same model and invoker.</summary>
    public EventDispatcher Events { get; } = new(model, extensions);

    /// <summary>Test seam of <c>CommandService</c>: runs on the scope's connection and transaction right before the
    /// guarded write of <see cref="Run"/>.</summary>
    public Action<DbConnection, DbTransaction>? BeforeWrite { get; set; }

    /// <summary>
    /// Validate and insert one record. A field with a <c>default</c> that the body leaves out starts at its default
    /// (design D6). Ok carries the new id; Invalid carries field errors in field order, rule errors in rule order, or
    /// one <c>unique</c> error. The new key is of the entity's key type: the submitted one for an assigned key (an existing key, live or
    /// not, is a <c>unique</c> error on <c>id</c>, add-record-keys D6), else the one the database generated.
    /// </summary>
    public WriteOutcome Create(SaveScope scope, EntityDef entity, JsonElement body)
    {
        var rules = RecordRules.ForCreate(model, entity);
        var command = Access.ExplicitCommand(model, entity, CommandKind.Create);
        Calculations.Require(entity, rules, command?.Handler, Subscribers(command));
        var submission = Aggregates.Split(entity, body);
        var owner = Owner(scope, entity, ref submission);
        var trustedErrors = new List<FieldError>();
        var trusted = TrustedSnapshots(scope, entity, ref submission, trustedErrors);
        var validation = WithDefaults(entity, submission.RootBody, FieldRules.Validate(entity, submission.RootBody));
        if (owner is { Value: { } ownerValue })
            validation = validation with { Values = new Dictionary<string, object?>(validation.Values, StringComparer.Ordinal) { [owner.Value.Field.Name] = ownerValue } };
        var errors = validation.Errors.ToList();
        errors.AddRange(trustedErrors);
        if (owner is { Error: { } ownerError }) errors.Add(ownerError);
        var (connection, tx) = (scope.Connection, scope.Transaction);

        // Step 1: reference checks join the other field errors (design D4); so do the items of the collections. Then the
        // snapshots are copied from the references (add-reference-snapshot D3).
        CheckReferences(scope, entity, validation, errors);
        CheckUnique(scope, entity, validation.Values, (RecordKey?)null, errors);
        CheckAssignedKey(scope, entity, validation.Values, errors);
        var plan = Aggregates.Validate(scope, entity, submission, null, errors);
        if (errors.Count > 0) return Invalid(InFieldOrder(entity.Fields, errors, entity.Children));
        validation = WithSnapshots(scope, entity, validation, null, trusted, errors);
        if (errors.Count > 0) return Invalid(InFieldOrder(entity.Fields, errors, entity.Children));

        var stored = Stored(entity, validation);
        var childErrors = Aggregates.Check(scope, plan); // the children's calculations and rules, after the root's field checks
        Dictionary<string, object?>? proposed = null;
        if (NeedsProposed(entity, rules, command))
        {
            // Steps 2 and 3: the proposed record (id null), its stored calculations, the rules on every field.
            proposed = ProposedForCreate(connection, tx, entity, validation);
            var calculated = StoredCalculations(entity, proposed, stored);

            // requiredWhen (add-conditions-audit-row-filter D5): after the stored calculations, before the rules.
            var ruleErrors = RequiredWhenErrors(entity, proposed);
            ruleErrors.AddRange(CheckRules(entity, rules, proposed, calculated));
            ruleErrors.AddRange(childErrors);
            if (ruleErrors.Count > 0) return Invalid(ruleErrors);

            // Step 4: the explicit create command's handler, with an empty input; it sees the submitted collections and
            // may replace them (add-handler-child-collections).
            if (command?.Handler is not null)
            {
                var handlerErrors = Handle(scope, entity, command, proposed, stored, calculated, NoInput,
                    HandlerChildren(scope, entity, plan, null), null, out var replaced);
                if (handlerErrors.Count > 0) return Invalid(handlerErrors);
                plan = AggregateWriter.Merge(plan, replaced);
            }
        }
        else if (childErrors.Count > 0) return Invalid(childErrors);

        // Step 5: the write.
        var insert = dialect.Writes.Insert(entity, stored);
        // An assigned key is the submitted one (its duplicate is the unique error); a generated key is read back with RETURNING.
        var assigned = entity.Key.Assigned ? AssignedKey(entity, validation.Values) : null;
        if (!TryWrite(entity, () => connection.ExecuteScalar(insert.Sql, Params(insert), tx), out var inserted, out var unique, assigned))
            return Invalid([unique!]);
        var newId = assigned ?? KeyValues.KeyOf(entity.Key,
            entity.Key.Type == KeyType.Int ? Convert.ToInt64(inserted, Inv) : dialect.Values.FromDb(entity.Id, inserted)!);
        // The children follow the root in the same transaction (D5); a unique violation there ends the core.
        var childAudit = Audits.On(scope) ? new List<ChildAudit>() : null;
        if (WriteCollections(scope, plan, newId, childAudit) is { } childWriteErrors) return Invalid(childWriteErrors);

        // Step 6 (group 8): the audit entries (D11), then the explicit create command's events, from the record as written
        // (with its new id).
        if (proposed is not null && entity.Key.Parts.Count == 1) proposed[entity.Id.Name] = KeyValues.Raw(entity.Key, newId);
        var entryId = AuditRecord(scope, entity, newId, AuditActions.Created, command?.QualifiedName, () => Audits.ForCreate(entity, stored), childAudit);
        ApprovalHooks?.After(scope, entity, newId, null, command?.QualifiedName);
        AuditWrite(scope, "RecordCreated", entity, newId, command?.QualifiedName);
        var eventErrors = FireEvents(scope.WithCause(entryId), command, entity, newId, NoInput, proposed);
        if (eventErrors.Count > 0) return Invalid(eventErrors);
        return WriteOutcome.Ok(newId);
    }

    /// <summary>
    /// Replace every declared field of the live record <paramref name="id"/> except its state fields (design D6); the key itself is
    /// never written (a body <c>id</c> equal to it is dropped, another one is a <c>readOnly</c> error, add-record-keys D6).
    /// NotFound when it is not live; NotAvailable (one <c>notAvailable</c> error) when <c>readonlyWhen</c> holds or an
    /// explicit <c>kind: update</c> command's <c>availableWhen</c> does not; Invalid as for <see cref="Create"/>.
    /// </summary>
    public WriteOutcome Update(SaveScope scope, EntityDef entity, RecordKey id, JsonElement body)
    {
        var rules = RecordRules.ForUpdate(model, entity);
        var command = Access.ExplicitCommand(model, entity, CommandKind.Update);
        Calculations.Require(entity, rules, command?.Handler, Subscribers(command));
        var submission = Aggregates.Split(entity, body);
        var (connection, tx) = (scope.Connection, scope.Transaction);

        // Step 1: live, availability (readonlyWhen and the explicit update availableWhen), the read-only fields
        // (field readonlyWhen, design D6), field validation, references.
        if (!Exists(connection, tx, entity, id)) return NotFound();
        if (ActionConditions.Update(model, entity) is { } condition && !Matches(connection, tx, entity, id, condition))
            return WriteOutcome.Failed(WriteStatus.NotAvailable, [StandardNotAvailable("Update", entity, id)]);

        var kept = ReadOnlyFields(connection, tx, entity, id);
        if (kept.Count > 0 && FieldReadOnlyRefusal(connection, tx, entity, id, kept, submission.RootBody) is { } fieldRefusal)
            return WriteOutcome.Failed(WriteStatus.NotAvailable, [fieldRefusal]);
        var trustedErrors = new List<FieldError>();
        var trusted = TrustedSnapshots(scope, entity, ref submission, trustedErrors);
        // An assigned key is never rewritten (add-record-keys D6): the same id is dropped, another one is a readOnly error.
        var keyErrors = new List<FieldError>();
        var keep = kept.Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
        if (entity.Key.Assigned)
        {
            submission = submission with { RootBody = TakeSentKey(entity, submission.RootBody, id, keyErrors) };
            foreach (var part in entity.Key.Parts) keep.Add(part.Name);
        }
        var validation = FieldRules.Validate(entity, submission.RootBody, keep.Count == 0 ? null : keep);
        var errors = validation.Errors.ToList();
        errors.AddRange(keyErrors);
        errors.AddRange(trustedErrors);

        // A reference is checked against its refWhen only when the update changes it (add-reference-snapshot D6).
        var before = NeedsBefore(entity) ? Reader.Read(connection, tx, entity, id) : null;
        CheckReferences(scope, entity, validation, errors, before);
        CheckUnique(scope, entity, validation.Values, id, errors);
        // The submitted collections against the stored live children (ids, references, field rules). A collection whose
        // readonlyWhen holds on the stored root refuses a changed array (409), before the child rules run; the entity-level
        // readonlyWhen above has already refused the whole update.
        var plan = ValidateCollections(scope, entity, submission, id, errors);
        if (plan.Collections.Count > 0 && Aggregates.ReadOnlyRefusal(scope, entity, id, plan, errors) is { } readOnly)
            return WriteOutcome.Failed(WriteStatus.NotAvailable, [readOnly]);
        if (errors.Count > 0) return Invalid(InFieldOrder(entity.Fields, errors, entity.Children));
        // A reference the update changes copies its snapshots; the others keep their stored values (D3).
        validation = WithSnapshots(scope, entity, validation, before, trusted, errors);
        if (errors.Count > 0) return Invalid(InFieldOrder(entity.Fields, errors, entity.Children));

        var stored = Stored(entity, validation);
        var childErrors = Aggregates.Check(scope, plan); // the children's calculations and rules, after the field checks
        Dictionary<string, object?>? proposed = null;
        if (NeedsProposed(entity, rules, command))
        {
            // Steps 2 and 3.
            proposed = ProposedForUpdate(connection, tx, entity, id, validation);
            var calculated = StoredCalculations(entity, proposed, stored);

            var ruleErrors = RequiredWhenErrors(entity, proposed);
            ruleErrors.AddRange(CheckRules(entity, rules, proposed, calculated));
            ruleErrors.AddRange(childErrors);
            if (ruleErrors.Count > 0) return Invalid(ruleErrors);

            // Step 4: the explicit update command's handler, with an empty input; it sees the submitted collections merged
            // with the stored ones and may replace them, past the collection readonlyWhen (add-handler-child-collections).
            if (command?.Handler is not null)
            {
                var handlerErrors = Handle(scope, entity, command, proposed, stored, calculated, NoInput,
                    HandlerChildren(scope, entity, plan, id), id, out var replaced);
                if (handlerErrors.Count > 0) return Invalid(handlerErrors);
                plan = AggregateWriter.Merge(plan, replaced);
            }
        }
        else if (childErrors.Count > 0) return Invalid(childErrors);

        // Step 5: the write.
        var approvalBefore = ApprovalHooks?.Before(scope, entity, id);
        // The stored row before the write, for the audit changes (one extra by-id read, only when audit is on).
        var auditBefore = stored.Count > 0 && Audits.On(scope) ? Reader.Read(connection, tx, entity, id) : null;
        // Every writable field kept at its stored value (field readonlyWhen) leaves nothing to UPDATE; the record was
        // found live in this transaction.
        if (stored.Count > 0)
        {
            var update = dialect.Writes.Update(entity, id, stored);
            if (!TryWrite(entity, () => connection.Execute(update.Sql, Params(update), tx), out var rows, out var unique))
                return Invalid([unique!]);
            if (rows == 0) return NotFound();
        }
        // The submitted collections follow the root in the same transaction (D5); a unique violation there ends the core.
        var childAudit = Audits.On(scope) ? new List<ChildAudit>() : null;
        if (WriteCollections(scope, plan, id, childAudit) is { } childWriteErrors) return Invalid(childWriteErrors);

        // Step 6 (group 8): the audit entries (D11; an UPDATE skipped because every writable field was kept has no root
        // changes), then the explicit update command's events.
        var entryId = AuditRecord(scope, entity, id, AuditActions.Updated, command?.QualifiedName, () => Audits.ForChange(entity, auditBefore, stored), childAudit);
        ApprovalHooks?.After(scope, entity, id, approvalBefore, command?.QualifiedName);
        AuditWrite(scope, "RecordUpdated", entity, id, command?.QualifiedName);
        var eventErrors = FireEvents(scope.WithCause(entryId), command, entity, id, NoInput, proposed);
        if (eventErrors.Count > 0) return Invalid(eventErrors);
        return WriteOutcome.Ok(id);
    }

    /// <summary>
    /// Soft-delete the live record <paramref name="id"/> (design D6): NotFound when it is not live; NotAvailable when an
    /// explicit <c>kind: delete</c> command's <c>availableWhen</c> does not hold; Referenced (one error per referencing
    /// entity in model order) when live records reference it; else <c>deleted_at</c> = now (UTC, milliseconds).
    /// </summary>
    public WriteOutcome Delete(SaveScope scope, EntityDef entity, RecordKey id)
    {
        var command = Access.ExplicitCommand(model, entity, CommandKind.Delete);
        var subscribers = Subscribers(command);
        if (command?.Handler is not null || subscribers.Count > 0) Calculations.Require(entity, null, command?.Handler, subscribers);
        var (connection, tx) = (scope.Connection, scope.Transaction);

        // A mapped entity may be read-only or have deletes disabled (the API answers 405 first; this guards other callers).
        if (!entity.DeleteAllowed)
            return WriteOutcome.Failed(WriteStatus.Disabled, [entity.Storage.ReadOnly
                ? new FieldError(null, "readOnlyEntity", $"{entity.Label.Text} is read-only.")
                : new FieldError(null, "deleteDisabled", $"{entity.Label.Text} cannot be deleted.")]);
        if (!Exists(connection, tx, entity, id)) return NotFound();
        if (ActionConditions.Delete(model, entity) is { } condition && !Matches(connection, tx, entity, id, condition))
            return WriteOutcome.Failed(WriteStatus.NotAvailable, [StandardNotAvailable("Delete", entity, id)]);

        var referenced = new List<FieldError>();
        string? display = null;
        foreach (var referencing in model.Entities)
        {
            long count = 0;
            // A child's owner field points at its root; the root's own children cascade, so they never refuse the delete.
            foreach (var field in referencing.Fields.Where(f => f.Type == FieldType.Ref && f.Target!.QualifiedName == entity.QualifiedName
                && !(referencing.OwnerField is { } owner && f.Name == owner.Name)))
            {
                var sql = dialect.QueryCompiler.Compile(QueryResolver.ReferencedByKey(referencing, field, id, dialect.Values)).Count;
                count += Convert.ToInt64(connection.ExecuteScalar(sql.Sql, Params(sql), tx), Inv);
            }
            if (count == 0) continue;
            display ??= Reader.Display(connection, tx, entity, id);
            referenced.Add(new FieldError(null, "referenced",
                $"{entity.Label.Text} {display} is used by {Text(count)} {Naming.Plural(referencing.Label.Text)}."));
        }
        if (referenced.Count > 0) return WriteOutcome.Failed(WriteStatus.Referenced, referenced);

        // Steps 2 and 4: the explicit delete command's handler on the stored record (its stored calculations as
        // stored); it may only accept or refuse. Step 3 has no rules to run (rules on kind: delete are a load error).
        Dictionary<string, object?>? before = null;
        if (command is not null && (command.Handler is not null || command.Emits.Count > 0))
        {
            before = Proposed(connection, tx, entity, id, NoInput);
            if (command.Handler is not null)
            {
                var handlerErrors = Handle(scope, entity, command, before, null, NoInput, NoInput,
                    HandlerChildren(scope, entity, AggregatePlan.Empty, id), id, out _);
                if (handlerErrors.Count > 0) return Invalid(handlerErrors);
            }
        }

        // Step 5: the write.
        var now = DateTime.UtcNow;
        var deletedAt = new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);
        var approvalBefore = ApprovalHooks?.Before(scope, entity, id);
        // Soft (any kind): the root first, then the live children with the same time (add-children-and-value-objects D5).
        // Hard (add-storage-mapping D8, D10): the children first, then the row; a foreign key that still references a row
        // refuses the delete, and the owner rolls everything back.
        List<(EntityDef Entity, RecordKey Id)> cascaded;
        try
        {
            if (entity.HasDeletedAt || entity.SoftDelete.IsSoft)
            {
                var delete = dialect.Writes.SoftDelete(entity, id, SoftDeleteValue(entity, deletedAt));
                if (connection.Execute(delete.Sql, Params(delete), tx) == 0) return NotFound();
                cascaded = CascadeChildren(scope, entity, id, deletedAt);
            }
            else
            {
                cascaded = CascadeChildren(scope, entity, id, deletedAt);
                var delete = dialect.Writes.HardDelete(entity, id);
                if (connection.Execute(delete.Sql, Params(delete), tx) == 0) return NotFound();
            }
        }
        catch (DbException ex) when (dialect.Errors.TryMapForeignKey(ex))
        {
            return WriteOutcome.Failed(WriteStatus.Referenced, [new FieldError(null, "referenced", ReferencedOutside)]);
        }

        // Step 6 (group 8): the audit entries (D11: the root's, then each cascaded child's), then the explicit delete
        // command's events, from the record before the delete.
        var entryId = AuditRecord(scope, entity, id, AuditActions.Deleted, command?.QualifiedName, () => [],
            Audits.On(scope) ? cascaded.Select(c => new ChildAudit(c.Entity, c.Id, AuditActions.Deleted, [])).ToList() : null);
        ApprovalHooks?.After(scope, entity, id, approvalBefore, command?.QualifiedName);
        AuditWrite(scope, "RecordDeleted", entity, id, command?.QualifiedName);
        var eventErrors = FireEvents(scope.WithCause(entryId), command, entity, id, NoInput, before);
        if (eventErrors.Count > 0) return Invalid(eventErrors);
        return WriteOutcome.Ok(id);
    }

    /// <summary>The 409 <c>referenced</c> message of a hard delete a database foreign key refuses (add-storage-mapping D1 item 14).</summary>
    internal const string ReferencedOutside = "This record is referenced by other rows in the database.";

    /// <summary>The deletion value of <paramref name="entity"/>'s soft delete in storage form: the platform
    /// <c>deletedAt</c> of a managed entity, else the mapped strategy's value (add-storage-mapping D8).</summary>
    internal object SoftDeleteValue(EntityDef entity, DateTime utcNow) =>
        entity.HasDeletedAt ? dialect.Values.ToDb(entity.DeletedAt, utcNow)! : dialect.Values.ToSoftDeleteDb(entity, utcNow);

    /// <summary>
    /// The uniqueness pre-check of a mapped entity (add-storage-mapping D1 item 3): for each unique field with a value in
    /// <paramref name="values"/>, a live row with the same value other than <paramref name="id"/> adds a <c>unique</c> error.
    /// Managed entities have a partial unique index instead.
    /// </summary>
    internal void CheckUnique(SaveScope scope, EntityDef entity, IReadOnlyDictionary<string, object?> values, RecordKey? id, List<FieldError> errors)
    {
        if (!entity.IsMapped) return;
        foreach (var field in entity.Fields.Where(f => f.Unique && !entity.Key.Parts.Contains(f) && f.Type != FieldType.Value))
        {
            if (!values.TryGetValue(field.Name, out var value) || value is null) continue;
            if (errors.Any(e => e.Field == field.Name)) continue;
            if (dialect.Values.ToDb(field, value) is not { } stored) continue;
            var count = dialect.QueryCompiler.Compile(QueryResolver.UniqueCountKey(entity, field, stored, id, dialect.Values)).Count;
            if (Convert.ToInt64(scope.Connection.ExecuteScalar(count.Sql, Params(count), scope.Transaction), Inv) > 0)
                errors.Add(new FieldError(field.Name, "unique", $"{field.Label.Text} is already used."));
        }
    }

    /// <summary><see cref="CheckUnique(SaveScope, EntityDef, IReadOnlyDictionary{string, object}, RecordKey, List{FieldError})"/> for an integer id
    /// (the child items of <c>AggregateWriter</c>).</summary>
    internal void CheckUnique(SaveScope scope, EntityDef entity, IReadOnlyDictionary<string, object?> values, long? id, List<FieldError> errors) =>
        CheckUnique(scope, entity, values, id is { } value ? RecordKey.Of(value) : null, errors);

    /// <summary>
    /// The existence check of an assigned key (add-record-keys D6): a row of the table with the submitted key, live or soft-deleted, adds
    /// the <c>unique</c> error <c>"&lt;Label&gt; &lt;key&gt; already exists."</c> at the id field. Nothing is checked when the key has
    /// another error or the entity's key is generated. The primary key backs this up for a concurrent insert (<see cref="TryWrite"/>).
    /// </summary>
    internal void CheckAssignedKey(SaveScope scope, EntityDef entity, IReadOnlyDictionary<string, object?> values, List<FieldError> errors)
    {
        if (!entity.Key.Assigned || errors.Any(e => entity.Key.Parts.Any(p => p.Name == e.Field))) return;
        if (entity.Key.Parts.Any(p => !values.TryGetValue(p.Name, out var raw) || raw is null)) return;
        var key = AssignedKey(entity, values);
        var exists = dialect.Writes.KeyExists(entity, key);
        // A composite key's duplicate is reported at its last part, the one a caller types last (add-composite-keys D4).
        if (scope.Connection.ExecuteScalar(exists.Sql, Params(exists), scope.Transaction) is not null)
            errors.Add(new FieldError(entity.Key.Parts[^1].Name, "unique", AlreadyExists(entity, key)));
    }

    /// <summary>The key of an assigned-key entity from its validated <paramref name="values"/>: the single part's raw value, or every
    /// part's in key order (a reference part by its target's key).</summary>
    private static RecordKey AssignedKey(EntityDef entity, IReadOnlyDictionary<string, object?> values) =>
        entity.Key.Parts.Count == 1 ? KeyValues.KeyOf(entity.Key, values[entity.Id.Name]!) : CompositeKey(entity, values);

    /// <summary>The key of a composite-keyed <paramref name="entity"/> from <paramref name="values"/>, one value per key part by field
    /// name (a reference part as a <see cref="RefValue"/>, a key or the target's raw key).</summary>
    internal static RecordKey CompositeKey(EntityDef entity, IReadOnlyDictionary<string, object?> values)
    {
        var raw = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var part in entity.Key.Parts)
            raw[part.Name] = part.Type == FieldType.Ref ? RefKey(part, values[part.Name]) is { } k ? KeyValues.Raw(part.Target!.KeyType, k) : null : values[part.Name];
        return KeyValues.KeyOf(entity.Key, raw);
    }

    /// <summary>The <c>unique</c> message of an assigned key that is taken: <c>"&lt;Label&gt; &lt;key&gt; already exists."</c>.</summary>
    internal static string AlreadyExists(EntityDef entity, RecordKey key) => $"{entity.Label.Text} {key.Text} already exists.";

    /// <summary>The key of an update body's <c>id</c> for an assigned key: the body without it, and a <c>readOnly</c> error
    /// <c>"Id cannot be changed."</c> in <paramref name="errors"/> unless it is the record's own key (add-record-keys D6).</summary>
    private static JsonElement TakeSentKey(EntityDef entity, JsonElement body, RecordKey id, List<FieldError> errors)
    {
        if (body.ValueKind != JsonValueKind.Object) return body;
        var parts = entity.Key.Parts;
        if (!parts.Any(p => body.TryGetProperty(p.Name, out _))) return body;
        // Every key part is read-only (add-composite-keys D4): a sent value that is not the record's own part is refused at that part.
        var raw = KeyValues.RawParts(entity.Key, id);
        for (var i = 0; i < parts.Count; i++)
        {
            if (!body.TryGetProperty(parts[i].Name, out var sent)) continue;
            var type = entity.Key.PartTypes[i];
            if (!(KeyValues.TryRead(sent, type, out var value) && value == KeyValues.KeyOf(type, raw[i])))
                errors.Add(new FieldError(parts[i].Name, "readOnly", $"{parts[i].Label.Text} cannot be changed."));
        }
        var rest = new JsonObject();
        foreach (var p in body.EnumerateObject())
            if (!parts.Any(part => part.Name == p.Name)) rest[p.Name] = JsonNode.Parse(p.Value.GetRawText());
        return JsonSerializer.SerializeToElement(rest);
    }

    /// <summary>
    /// <paramref name="key"/> as a key of <paramref name="entity"/>'s own key type: a key from the wire is typed by guessing (a string
    /// key that looks like a lowercase uuid arrives uuid-typed), so every key that enters the engine is parsed again from its text. Null
    /// when it does not parse as that type, or is composite.
    /// </summary>
    internal static RecordKey? NormalizeKey(EntityDef entity, RecordKey key)
    {
        if (entity.Key.Parts.Count > 1)
            return key.Types.Count == entity.Key.Parts.Count && key.Types.Zip(entity.Key.PartTypes, (t, k) => t == KeyValues.PartType(k)).All(x => x) ? key : null;
        var type = KeyValues.PartType(entity.Key.Type);
        if (key.IsComposite) return null;
        if (key.Types[0] == type) return key;
        return RecordKey.TryParse(key.Text, type, out var parsed) ? parsed : null;
    }

    /// <summary>The collections of the submission against the stored children of the root <paramref name="rootId"/> (null on create);
    /// nothing is read without a collection, so entities with any key type save without the integer-only aggregate code.</summary>
    private AggregatePlan ValidateCollections(SaveScope scope, EntityDef entity, AggregateSubmission submission, RecordKey? rootId, List<FieldError> errors) =>
        submission.Collections.Count == 0 ? AggregatePlan.Empty : Aggregates.Validate(scope, entity, submission, rootId, errors);

    private IReadOnlyList<FieldError>? WriteCollections(SaveScope scope, AggregatePlan plan, RecordKey rootId, List<ChildAudit>? audit) =>
        plan.Collections.Count == 0 ? null : Aggregates.Write(scope, plan, rootId, audit);

    private List<(EntityDef Entity, RecordKey Id)> CascadeChildren(SaveScope scope, EntityDef entity, RecordKey id, DateTime deletedAt) =>
        entity.Children.Count == 0 ? [] : Aggregates.Cascade(scope, entity, id, deletedAt);

    /// <summary>The collections a handler's record carries; none for an entity without collections.</summary>
    private Dictionary<string, ChildRecords> HandlerChildren(SaveScope scope, EntityDef entity, AggregatePlan plan, RecordKey? rootId) =>
        entity.Children.Count == 0 ? new(StringComparer.Ordinal) : Aggregates.ForHandler(scope, entity, plan, rootId);

    /// <summary>The audit entry of a write; null when audit is off. The audit trail still takes integer ids (groups 12 and 15).</summary>
    private long? AuditRecord(SaveScope scope, EntityDef entity, RecordKey id, string action, string? command,
        Func<List<AuditChange>> changes, IReadOnlyList<ChildAudit>? children) =>
        Audits.On(scope) ? Audits.Record(scope, entity, id, action, command, changes, children) : null;

    /// <summary>The stored runs of idempotent commands (add-idempotent-commands D4); null disables replay handling
    /// (standalone services without the runtime platform context). Set by <see cref="ApprovalRuntimeContext"/>.</summary>
    internal Karu.Data.Commands.CommandRequestStore? Requests { get; set; }

    /// <summary>
    /// <see cref="RunOnce"/>, with the replay handling of an idempotent command (add-idempotent-commands D3): after the
    /// live check and input validation, a request whose key is stored for this command and record answers Ok when the
    /// caller and the other inputs match (nothing runs), and NotAvailable <c>requestKeyReused</c> when they do not. A
    /// successful run stores its request in the same transaction; a failed one stores nothing.
    /// </summary>
    public WriteOutcome Run(SaveScope scope, CommandDef command, RecordKey id, JsonElement input)
    {
        if (model.FindEntity(command.Entity) is { } target)
        {
            if (NormalizeKey(target, id) is not { } normalized) return WriteOutcome.Failed(WriteStatus.NotFound, CommandNotFound(target, id));
            id = normalized;
        }
        if (command.Idempotent is not { } keyName || Requests is not { } requests || SystemRefused(scope, command)
            || command.Kind != CommandKind.Custom || model.FindEntity(command.Entity) is not { } entity
            || !Exists(scope.Connection, scope.Transaction, entity, id))
            return RunOnce(scope, command, id, input);
        var validation = FieldRules.ValidateFields(command.Input, input.ValueKind == JsonValueKind.Undefined ? EmptyObject() : input, command.Label.Text);
        if (!validation.IsValid || Karu.Data.Commands.CommandRequest.Of(command, id, validation.Values, scope.InitiatingActor?.Id) is not { } request)
            return RunOnce(scope, command, id, input);
        switch (requests.Find(scope.Connection, scope.Transaction, request))
        {
            case Karu.Data.Commands.RequestMatch.Replay: return WriteOutcome.Ok(id);
            case Karu.Data.Commands.RequestMatch.Reused:
                var label = command.Input.First(f => f.Name == keyName).Label.Text;
                return WriteOutcome.Failed(WriteStatus.NotAvailable, [new FieldError(keyName, "requestKeyReused",
                    $"{label} '{request.Key}' was already used for {command.Label.Text} with other input; send a new key.")]);
        }
        var outcome = RunOnce(scope, command, id, input);
        if (outcome.IsOk && scope.Request.DataFailure is null) requests.Record(scope.Connection, scope.Transaction, request, Now());
        return outcome;
    }

    /// <summary>A System command from outside the platform (refused by <see cref="RunOnce"/>).</summary>
    private static bool SystemRefused(SaveScope scope, CommandDef command) =>
        scope.PlatformOrigin is null && (command.SystemOnly || (command.Roles.Count == 1 && command.Roles[0] == "System"));

    /// <summary>
    /// Run the custom <paramref name="command"/> on the live record <paramref name="id"/> (commands design D7):
    /// (1) live (NotFound with one <c>notFound</c> error); (2) input validation, an undefined element counting as
    /// <c>{}</c>, reference inputs live (Invalid); (3) availability (NotAvailable); (4) <c>sets</c> and the transition
    /// target, checked against the target fields (Invalid); stored calculations and rules; (5) the update guarded by the
    /// transition's <c>from</c> states (a miss is NotFound or NotAvailable). A collection command applies its action after
    /// availability (<see cref="CollectionActionStep"/>); the proposed collection is written after the root, in the same
    /// transaction, unless the handler replaces it.
    /// </summary>
    /// <exception cref="ArgumentException">The command is a <c>kind</c> command, or its entity is not in the model.</exception>
    private WriteOutcome RunOnce(SaveScope scope, CommandDef command, RecordKey id, JsonElement input)
    {
        // Caller.Unrestricted, role/name spoofing and no-role mode never create internal platform provenance.
        // Trusted completions/subscribers bypass only user permissions; all business checks below still run.
        if (SystemRefused(scope, command))
            return Invalid([new FieldError(null, "forbidden", "System commands may only be run by the platform.")]);
        if (command.Kind != CommandKind.Custom)
            throw new ArgumentException($"Command {command.Name} is a kind: {command.Kind.ToString().ToLowerInvariant()} command; it runs as the standard action", nameof(command));
        var entity = model.FindEntity(command.Entity)
            ?? throw new ArgumentException($"Command {command.Name} runs on {command.Entity}, which the model does not hold", nameof(command));
        var body = input.ValueKind == JsonValueKind.Undefined ? EmptyObject() : input;
        var rules = RecordRules.ForCommand(entity, command);
        Calculations.Require(entity, rules, command.Handler, Subscribers(command));
        var (connection, tx) = (scope.Connection, scope.Transaction);

        // 1. Live.
        if (!Exists(connection, tx, entity, id))
            return WriteOutcome.Failed(WriteStatus.NotFound, CommandNotFound(entity, id));

        // 2. Input.
        var validation = FieldRules.ValidateFields(command.Input, body, command.Label.Text);
        var errors = validation.Errors.ToList();
        foreach (var field in command.Input.Where(f => f.Type == FieldType.Ref))
        {
            if (!validation.Values.TryGetValue(field.Name, out var value) || RefKey(field, value) is not { } refId) continue;
            var target = model.FindEntity(field.Target!.QualifiedName)
                ?? throw new InvalidOperationException($"Unknown entity '{field.Target.QualifiedName}'.");
            if (!Reachable(scope, target, refId))
                errors.Add(new FieldError(field.Name, "reference", $"{target.Label.Text} {Text(refId)} does not exist."));
        }
        if (errors.Count > 0) return Invalid(InFieldOrder(command.Input, errors));

        // 3. Availability.
        if (ActionConditions.Command(command) is { } condition && !Matches(connection, tx, entity, id, condition))
            return WriteOutcome.Failed(WriteStatus.NotAvailable, [CommandNotAvailable(connection, tx, command, entity, id)]);

        // 3b. The collection action (add-collection-commands D5): the proposed collection, validated, calculated and
        // checked by its child rules, whose errors join the root's rule errors below.
        var actionPlan = AggregatePlan.Empty;
        List<FieldError> childErrors = [];
        if (command.Collection is not null
            && CollectionActions.Run(scope, command, entity, id, validation.Values, out actionPlan, out childErrors) is { } refused)
            return refused;

        // 4. Values: sets, checked against the target fields, then the transition target.
        var (values, setErrors) = SetValues(command, entity, validation, scope.Caller);
        if (setErrors.Count > 0) return Invalid(setErrors);
        if (command.Transition is { } t) values[t.Field] = t.To;

        var stored = values.ToDictionary(kv => kv.Key, kv => dialect.Values.ToDb(entity.Field(kv.Key)!, kv.Value));
        Dictionary<string, object?>? proposed = null;
        var collections = actionPlan;
        if (NeedsProposed(entity, rules, command))
        {
            // add-extension-sdk D8 steps 2 and 3: the stored record plus sets and the transition target, its stored
            // calculations (joining the guarded update), then the entity's rules and the command's.
            proposed = ProposedForCommand(connection, tx, entity, id, values);
            var calculated = StoredCalculations(entity, proposed, stored);

            var ruleErrors = RequiredWhenErrors(entity, proposed);
            ruleErrors.AddRange(CheckRules(entity, rules, proposed, calculated));
            ruleErrors.AddRange(childErrors);
            if (ruleErrors.Count > 0) return Invalid(ruleErrors);

            // Step 4: the command's handler, with the validated input values. A collection it replaces wins over the
            // collection action's.
            if (command.Handler is not null)
            {
                // It sees the collection with the action applied (add-collection-commands D6).
                var handlerErrors = Handle(scope, entity, command, proposed, stored, calculated, validation.Values,
                    HandlerChildren(scope, entity, actionPlan, id), id, out var replaced);
                if (handlerErrors.Count > 0) return Invalid(handlerErrors);
                collections = AggregateWriter.Merge(actionPlan, replaced);
            }
        }
        else if (childErrors.Count > 0) return Invalid(childErrors);
        CollectionActions.EnsureFilled(command, actionPlan, collections);

        // 5. Guarded write. A command with only a handler that changed nothing (and no stored calculation) has
        // nothing to write; the record was found live in this transaction. Collections the handler replaced follow the
        // root in the same transaction.
        var childAudit = collections.Collections.Count > 0 && Audits.On(scope) ? new List<ChildAudit>() : null;
        if (stored.Count == 0)
        {
            if (WriteCollections(scope, collections, id, childAudit) is { } onlyChildErrors) return Invalid(onlyChildErrors);
            return WithEvents(scope, command, entity, id, validation.Values, proposed,
                AuditRecord(scope, entity, id, AuditActions.Command, command.QualifiedName, () => [], childAudit));
        }
        UpdateGuard? guard = null;
        if (command.Transition is { } tr)
        {
            var stateField = entity.Field(tr.Field)!;
            guard = new UpdateGuard(tr.Field, tr.From.Select(v => dialect.Values.ToDb(stateField, v)).ToList());
        }
        var approvalBefore = ApprovalHooks?.Before(scope, entity, id);
        var auditBefore = Audits.On(scope) ? Reader.Read(connection, tx, entity, id) : null;
        var update = dialect.Writes.Update(entity, id, stored, guard);
        BeforeWrite?.Invoke(connection, tx);
        if (!TryWrite(entity, () => connection.Execute(update.Sql, Params(update), tx), out var rows, out var unique))
            return Invalid([unique!]);
        if (rows == 0)
        {
            // A concurrent change: the record is gone, or (guarded) its state left the from states.
            if (!Exists(connection, tx, entity, id))
                return WriteOutcome.Failed(WriteStatus.NotFound, CommandNotFound(entity, id));
            return WriteOutcome.Failed(WriteStatus.NotAvailable, [CommandNotAvailable(connection, tx, command, entity, id)]);
        }
        if (WriteCollections(scope, collections, id, childAudit) is { } childWriteErrors) return Invalid(childWriteErrors);

        var entryId = AuditRecord(scope, entity, id, AuditActions.Command, command.QualifiedName, () => Audits.ForChange(entity, auditBefore, stored), childAudit);
        ApprovalHooks?.After(scope, entity, id, approvalBefore, command.QualifiedName);
        return WithEvents(scope, command, entity, id, validation.Values, proposed, entryId);
    }

    /// <summary>Step 6 and 7 of a command run: its events (group 8), then Ok.</summary>
    private static WriteOutcome WithEvents(SaveScope scope, CommandDef command, EntityDef entity, RecordKey id,
        IReadOnlyDictionary<string, object?> input, IReadOnlyDictionary<string, object?>? written, long? auditEntry)
    {
        scope.Pipeline.AuditWrite(scope, "CommandExecuted", entity, id, command.QualifiedName);
        var eventErrors = FireEvents(scope.WithCause(auditEntry), command, entity, id, input, written);
        return eventErrors.Count > 0 ? Invalid(eventErrors) : WriteOutcome.Ok(id);
    }

    /// <summary>Only approval-correlated trusted writes are audited, never general CRUD. Audit precedes events and
    /// root commit; a database failure escapes immediately so the owner rolls back before making any further query.</summary>
    private void AuditWrite(SaveScope scope, string action, EntityDef entity, RecordKey key, string? command)
    {
        if (ApprovalAudit is null || scope.PlatformOrigin?.AuditCorrelation is not { } requestId) return;
        var request = new ApprovalRepository(dialect).GetRequest(scope.Connection, scope.Transaction, requestId)
            ?? throw new InvalidOperationException("Approval audit correlation does not identify a request.");
        var entityQuery = dialect.QueryCompiler.Compile(new PlatformQuery(PlatformTable.EntityType,
            [PlatformColumn.Id], PlatformColumn.QualifiedName, entity.QualifiedName));
        var entityId = scope.Connection.QuerySingle<long>(entityQuery.Sql, entityQuery.Parameters, scope.Transaction);
        ApprovalAudit.Append(scope.Connection, scope.Transaction, new ApprovalAuditEntry(requestId, null, action,
            scope.InitiatingActor?.Id, "System", command, entityId, key, null, request.ModelCommit,
            scope.ModelCommit ?? throw new InvalidOperationException("Approval audit requires the running model commit."), Now()));
    }

    /// <summary>The error code of a handler's refusal (command-handlers \"Handler errors\").</summary>
    public const string HandlerCode = "handler";

    private static readonly IReadOnlyDictionary<string, object?> NoInput = new Dictionary<string, object?>();

    /// <summary>
    /// The entry condition of steps 2-4 (D7): stored calculations, rules, a handler or <c>emits</c>. Without any of them
    /// the fast path writes the validated values directly, as before handlers existed.
    /// </summary>
    private static bool NeedsProposed(EntityDef entity, IReadOnlyList<string> rules, CommandDef? command) =>
        RecordCalculations.HasStored(entity) || entity.Fields.Any(f => f.RequiredWhen is not null) || rules.Count > 0 || command is { Handler: not null } || command is { Emits.Count: > 0 };

    /// <summary>
    /// D7 step 4, the handler of <paramref name="command"/> (a custom command, or the explicit create, update or delete
    /// command of a standard action), after the rules have passed:
    /// <list type="bullet">
    /// <item>a. invoke it with the record of <see cref="RecordCalculations.ForRules"/> (every field) and the input record
    /// (<paramref name="input"/>, the validated input values; none for standard commands). A failure throws
    /// <see cref="ExtensionFailedException"/>; its errors return as <c>handler</c> errors in handler order;</item>
    /// <item>b. check each change: not the id, a computed, unknown or state field; none at all from a delete handler
    /// (<paramref name="write"/> null); the field rules of the field; a reference to a live record. Each problem throws
    /// <see cref="ExtensionFailedException"/> naming the handler;</item>
    /// <item>c. overlay the changes on <paramref name="proposed"/> and on <paramref name="write"/>, and recalculate the
    /// stored calculations into both;</item>
    /// <item>d. with at least one change, run the entity's rules again (their errors return, code <c>rule</c>).</item>
    /// </list>
    /// The handler's record carries <paramref name="children"/> (add-handler-child-collections). A collection it replaces
    /// (a change under a collection name, a JSON array) is validated as a submitted collection of the root
    /// <paramref name="rootId"/> (null on create); a problem there throws <see cref="ExtensionFailedException"/>. Its child
    /// calculations and rules run in step d. The validated plan returns in <paramref name="collections"/> for the write;
    /// the collection's <c>readonlyWhen</c> does not apply to it.
    /// Returns the errors that make the save Invalid; empty when the handler accepted.
    /// </summary>
    private List<FieldError> Handle(SaveScope scope, EntityDef entity, CommandDef command, Dictionary<string, object?> proposed,
        Dictionary<string, object?>? write, IReadOnlyDictionary<string, object?> calculated, IReadOnlyDictionary<string, object?> input,
        IReadOnlyDictionary<string, ChildRecords> children, RecordKey? rootId, out AggregatePlan collections)
    {
        collections = AggregatePlan.Empty;
        var handler = command.Handler!;
        var (connection, tx) = (scope.Connection, scope.Transaction);
        var invoker = extensions ?? throw new InvalidOperationException(
            $"{entity.QualifiedName} has the command handler {handler}, so the record and command services need an extension invoker (IExtensionInvoker); none was given.");

        // a. Invoke.
        var record = new Dictionary<string, object?>(proposed, StringComparer.Ordinal);
        foreach (var (name, items) in children) record[name] = items;
        var call = new HandlerInput(command.QualifiedName, Calculations.ForRules(entity, record, calculated),
            Calculations.InputRecord(command, WithInputReferences(connection, tx, command, input)),
            scope.Request.Id, scope.Request.NextInvocation(), scope.Subscriber);
        var contract = model.FindContract(handler)!;
        var services = new HandlerServices(new HandlerData(scope, contract), scope.Caller.Subject ?? scope.Caller.Name, Now());
        var outcome = invoker.InvokeHandlerAsync(handler, call.ToJson(), services).GetAwaiter().GetResult();
        if (scope.Request.DataFailure is { } dataFailure) return [new FieldError(null, HandlerCode, dataFailure)];
        if (outcome.Failure is { } failure)
            throw outcome.Port is { } port
                ? new PortFailedException(outcome.Contract, port, failure, scope.Request.Id)
                : new ExtensionFailedException(outcome.Contract, failure);
        if (outcome.Kind != SdkKind.CommandHandler || outcome.Valid is null)
            throw HandlerFailed(handler, "the invoker returned no handler outcome.");
        if (outcome.Valid == false)
            return outcome.Errors.Select(e => new FieldError(e.Field, HandlerCode, e.Message)).ToList();
        if (outcome.Changes.Count == 0) return [];

        // b. Check each change in the engine. A changed reference whose target does not meet its refWhen is a business
        // refusal (422 reference at the field, add-reference-snapshot D6), not a handler failure.
        var changes = new List<(FieldDef Field, object? Value)>(outcome.Changes.Count);
        var unavailable = new List<FieldError>();
        var sentSnapshots = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        var replaced = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var (name, json) in outcome.Changes)
        {
            if (entity.Child(name) is not null)
            {
                if (write is null) throw HandlerFailed(handler, $"a delete handler cannot change the record; it replaced '{name}'.");
                replaced[name] = json;
                continue;
            }
            if (entity.Key.Parts.Any(p => p.Name == name)) throw HandlerFailed(handler, $"the handler changed '{name}', the record id.");
            var field = entity.Field(name);
            if (field is null || (entity.HasDeletedAt && field.Name == entity.DeletedAt.Name))
                throw HandlerFailed(handler, $"the handler changed '{name}', which '{entity.QualifiedName}' does not have.");
            if (field.IsComputed) throw HandlerFailed(handler, $"the handler changed '{name}', which is computed.");
            if (write is null) throw HandlerFailed(handler, $"a delete handler cannot change the record; it changed '{name}'.");
            if (entity.IsStateField(field))
                throw HandlerFailed(handler, $"the handler changed '{name}', a state field; state fields change only through transition.");
            if (entity.IsOwnerField(field))
                throw HandlerFailed(handler, $"the handler changed '{name}', the owner field; the platform sets it when the record is created.");
            // A snapshot is checked once every reference change is known (add-reference-snapshot D4).
            if (field.IsSnapshot)
            {
                sentSnapshots[name] = json;
                continue;
            }

            // A value field is one whole nested object, checked by the value-field rules (part errors at billing.city).
            var writable = field.Type == FieldType.Value
                ? new FieldDef(field.Name, field.Type, field.Column, field.Label, required: field.Required, valueObject: field.ValueObject,
                    parts: field.Parts.Select(Writable).ToList())
                : Writable(field);
            var check = FieldRules.ValidateFields([writable], JsonSerializer.SerializeToElement(new JsonObject { [name] = JsonNode.Parse(json.GetRawText()) }),
                entity.Label.Text);
            if (!check.IsValid)
                throw HandlerFailed(handler, $"the handler set '{name}' to {Shown(json)}: " +
                    string.Join(" ", check.Errors.Select(e => field.Type == FieldType.Value ? $"{e.Field}: {e.Message}" : e.Message)));
            var value = check.Values[name];
            if (field.Type == FieldType.Ref && RefKey(field, value) is { } refId)
            {
                if (!Exists(connection, tx, Target(field), refId))
                    throw HandlerFailed(handler, $"the handler set '{name}' to {Text(refId)}: {Target(field).Label.Text} {Text(refId)} does not exist.");
                if (Changed(field, proposed, refId) && Unavailable(scope, field, refId) is { } refused)
                    unavailable.Add(refused);
            }
            changes.Add((field, value));
        }
        if (unavailable.Count > 0) return InFieldOrder(entity.Fields, unavailable);
        if (SnapshotReader.Has(entity)) HandlerSnapshots(scope, entity, handler, proposed, changes, sentSnapshots);

        // c. Overlay the changes, then recalculate the stored calculations from the changed record.
        foreach (var (field, value) in changes)
        {
            proposed[field.Name] = field.Type == FieldType.Ref && RefKey(field, value) is { } refId
                ? new RefValue(refId, Reader.Display(connection, tx, Target(field), refId))
                : value;
            // Expand writes a value field as its part columns (billing.city), a null one as all NULL.
            foreach (var (column, stored) in Expand(entity, new Dictionary<string, object?> { [field.Name] = value })) write![column] = stored;
        }
        var recalculated = StoredCalculations(entity, proposed, write!);
        if (replaced.Count > 0)
        {
            var itemErrors = new List<FieldError>();
            var unavailableItems = new List<FieldError>();
            collections = Aggregates.Validate(scope, entity, new AggregateSubmission(EmptyObject(), replaced), rootId, itemErrors,
                unavailable: unavailableItems, trusted: true);
            if (itemErrors.Count == 0 && unavailableItems.Count > 0) return unavailableItems;
            if (itemErrors.Count > 0)
                throw HandlerFailed(handler, "the handler replaced a collection with invalid items: " +
                    string.Join(" ", itemErrors.Select(e => $"{e.Field}: {e.Message}")));
        }

        // d. requiredWhen on the changed record (D5), then the entity's rules, which hold for every stored record; the
        // command's rules guarded the request only. Then the calculations and rules of the replaced collections' items.
        var afterErrors = RequiredWhenErrors(entity, proposed);
        afterErrors.AddRange(CheckRules(entity, entity.Rules, proposed, recalculated));
        afterErrors.AddRange(Aggregates.Check(scope, collections));
        return afterErrors;
    }

    /// <summary>
    /// D3 and D4 for a handler's changes: a reference it changes copies its snapshots into <paramref name="changes"/>,
    /// except those it sends itself, which are checked with their fields' rules and kept. A snapshot it sends without
    /// changing its reference must equal the record's value (then it is ignored); another value fails the handler.
    /// </summary>
    private void HandlerSnapshots(SaveScope scope, EntityDef entity, string handler, IReadOnlyDictionary<string, object?> proposed,
        List<(FieldDef Field, object? Value)> changes, IReadOnlyDictionary<string, JsonElement> sent)
    {
        var changed = changes.Where(c => c.Field.Type == FieldType.Ref && ChangedValue(c.Field, proposed, c.Value))
            .ToDictionary(c => c.Field.Name, c => c.Value, StringComparer.Ordinal);
        foreach (var (name, json) in sent)
        {
            var field = entity.Field(name)!;
            var reference = field.Snapshot!.Reference;
            var check = FieldRules.ValidateFields([Writable(field)], JsonSerializer.SerializeToElement(new JsonObject { [name] = JsonNode.Parse(json.GetRawText()) }),
                entity.Label.Text);
            if (!check.IsValid)
                throw HandlerFailed(handler, $"the handler set '{name}' to {Shown(json)}: " + string.Join(" ", check.Errors.Select(e => e.Message)));
            var value = check.Values[name];
            if (changed.ContainsKey(reference)) changes.Add((field, value));
            else if (!SameStored(entity, field, value, proposed.GetValueOrDefault(name)))
                throw HandlerFailed(handler, $"the handler changed '{name}', a snapshot of {field.Snapshot.Path}; it is copied when {reference} is set.");
        }
        foreach (var (name, value) in changed)
        {
            var reference = entity.Field(name)!;
            var snapshots = SnapshotReader.Of(entity, reference).Where(s => !sent.ContainsKey(s.Name)).ToList();
            if (snapshots.Count == 0) continue;
            var copied = RefKey(reference, value) is { } id
                ? Snapshots.Read(scope.Connection, scope.Transaction, entity, reference, new[] { id }).GetValueOrDefault(id)
                : null;
            foreach (var s in snapshots) changes.Add((s, copied?.GetValueOrDefault(s.Name)));
        }
    }

    /// <summary>The input values with each reference input resolved to a <see cref="RefValue"/> (display text read in
    /// <paramref name="tx"/>), as the handler's input record needs.</summary>
    private Dictionary<string, object?> WithInputReferences(DbConnection connection, DbTransaction tx, CommandDef command, IReadOnlyDictionary<string, object?> input)
    {
        var values = new Dictionary<string, object?>(input, StringComparer.Ordinal);
        foreach (var field in command.Input.Where(f => f.Type == FieldType.Ref))
            if (values.TryGetValue(field.Name, out var value) && value is not RefValue && RefKey(field, value) is { } refId)
                values[field.Name] = new RefValue(refId, Reader.Display(connection, tx, Target(field), refId));
        return values;
    }

    /// <summary>A copy of <paramref name="field"/> with its value rules but neither read-only nor computed, so
    /// <see cref="FieldRules.ValidateFields"/> checks a handler's value instead of reporting <c>readOnly</c>.</summary>
    private static FieldDef Writable(FieldDef field) =>
        new(field.Name, field.Type, field.Column, field.Label, required: field.Required,
            min: field.Min, max: field.Max, enumValues: field.EnumValues, enumLabels: field.EnumLabels,
            precision: field.Precision, scale: field.Scale, target: field.Target);

    /// <summary>A change value as the log shows it: a string without quotes, any other JSON as written.</summary>
    private static string Shown(JsonElement json) => json.ValueKind == JsonValueKind.String ? json.GetString()! : json.GetRawText();

    private static ExtensionFailedException HandlerFailed(string handler, string message) =>
        new(handler, Karu.Extensions.InProcessInvoker.Failed(handler, message));

    /// <summary>
    /// D7 step 6 (design D8): after the write, the events of <paramref name="command"/>'s <c>emits</c> fire with
    /// <paramref name="input"/> (the validated command input; empty for standard commands) and <paramref name="written"/>
    /// (the proposed record with the handler's changes and the stored calculations; for a delete, the record before the
    /// delete; the new id is <paramref name="id"/>), through <see cref="EventDispatcher.Fire"/>. The returned errors make
    /// the core return Invalid, so the wrapper rolls everything back. <paramref name="written"/> is not null whenever the
    /// command has <c>emits</c> (<see cref="NeedsProposed"/>). No command (an implicit action) fires nothing.
    /// </summary>
    private static IReadOnlyList<FieldError> FireEvents(SaveScope scope, CommandDef? command, EntityDef entity, RecordKey id,
        IReadOnlyDictionary<string, object?> input, IReadOnlyDictionary<string, object?>? written) =>
        command is null || command.Emits.Count == 0 ? [] : scope.Pipeline.Events.Fire(scope, command, entity, id, input, written);

    /// <summary>The subscribers of every event <paramref name="command"/> emits, in emits order then model order (for
    /// <see cref="RecordCalculations.Require"/>); empty without a command.</summary>
    private IReadOnlyList<SubscriberDef> Subscribers(CommandDef? command) =>
        command is null || command.Emits.Count == 0 ? [] : command.Emits.SelectMany(model.SubscribersOf).ToList();

    /// <summary>
    /// Runs one write statement; a unique violation becomes <paramref name="unique"/> and false. The caller must then
    /// return without touching the connection again (PostgreSQL has aborted the transaction). A violation of the primary key of an
    /// assigned <paramref name="key"/> is <c>"&lt;Label&gt; &lt;key&gt; already exists."</c>.
    /// </summary>
    private bool TryWrite<T>(EntityDef entity, Func<T> statement, out T result, out FieldError? unique, RecordKey? key = null)
    {
        try
        {
            result = statement();
            unique = null;
            return true;
        }
        catch (DbException ex) when (dialect.Errors.TryMapUnique(ex, entity) is { } fieldName)
        {
            result = default!;
            var label = entity.Field(fieldName)?.Label.Text ?? fieldName;
            // The primary key of an assigned key: a concurrent insert of the same key (add-record-keys D6).
            unique = key is not null && entity.Key.Parts.Any(p => p.Name == fieldName)
                ? new FieldError(entity.Key.Parts[^1].Name, "unique", AlreadyExists(entity, key))
                : new FieldError(fieldName, "unique", $"{label} is already used.");
            return false;
        }
    }

    /// <summary>
    /// The <c>sets</c> values keyed by target field: <c>$input.x</c> the validated input, <c>$now</c> the clock's UTC
    /// time truncated to milliseconds (its UTC date for a date field), <c>$user</c> the caller's name. They are checked
    /// with the target fields' rules (for example <c>max</c> or <c>required</c>), errors on the target field.
    /// </summary>
    private (Dictionary<string, object?> Values, List<FieldError> Errors) SetValues(
        CommandDef command, EntityDef entity, ValidationResult input, Caller caller)
    {
        if (command.Sets.Count == 0) return (new Dictionary<string, object?>(StringComparer.Ordinal), []);

        var ticks = _time.GetUtcNow().UtcDateTime.Ticks;
        var now = new DateTime(ticks - ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);
        var targets = new List<FieldDef>();
        var json = new JsonObject();
        foreach (var set in command.Sets)
        {
            var target = entity.Field(set.Field)
                ?? throw new InvalidOperationException($"Command {command.Name} sets {set.Field}, which {entity.Name} does not declare.");
            object? value = set.Token.Kind switch
            {
                SetTokenKind.Input => input.Values.TryGetValue(set.Token.InputName!, out var v) ? v : null,
                SetTokenKind.Now => target.Type == FieldType.Date ? DateOnly.FromDateTime(now) : now,
                SetTokenKind.User => caller.Name,
                _ => throw new NotSupportedException(set.Token.Kind.ToString()),
            };
            targets.Add(target);
            json[target.Name] = BodyJson.ToNode(value);
        }

        // Re-check with the target fields' rules; the input rules and the load-time type checks do not cover them all.
        var check = FieldRules.ValidateFields(targets, JsonSerializer.SerializeToElement(json), entity.Label.Text);
        if (!check.IsValid) return (new Dictionary<string, object?>(), InFieldOrder(entity.Fields, check.Errors.ToList()));
        return (new Dictionary<string, object?>(check.Values, StringComparer.Ordinal), []);
    }

    /// <summary>
    /// Create rule for defaults (design D6): each field with a <c>default</c> that <paramref name="body"/> leaves out
    /// takes the default, and its <c>required</c> error is dropped. Without such fields the validation is returned as is.
    /// </summary>
    internal static ValidationResult WithDefaults(EntityDef entity, JsonElement body, ValidationResult validation)
    {
        var defaulted = entity.Fields
            .Where(f => f.Default is not null && !(body.ValueKind == JsonValueKind.Object && body.TryGetProperty(f.Name, out _)))
            .ToList();
        if (defaulted.Count == 0) return validation;

        var values = validation.Values.ToDictionary(kv => kv.Key, kv => kv.Value);
        foreach (var f in defaulted) values[f.Name] = f.Default;
        var names = defaulted.Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
        var errors = validation.Errors.Where(e => !(e.Code == "required" && e.Field is { } n && names.Contains(n))).ToList();
        return new ValidationResult(values, errors);
    }

    /// <summary>
    /// The reference checks of step 1 (add-reference-snapshot D7), per reference in field order: a <c>reference</c> error
    /// when the target has no live record, or no record the caller may see under the target's ownership
    /// (<see cref="Reachable"/>); then, for a reference that is set or changed (it differs from <paramref name="before"/>,
    /// the stored record of an update; null on create), its <c>refWhen</c> (<see cref="Unavailable"/>), whose refusals go
    /// to <paramref name="unavailable"/> when given.
    /// </summary>
    internal void CheckReferences(SaveScope scope, EntityDef entity, IReadOnlyDictionary<string, object?> values, List<FieldError> errors,
        IReadOnlyDictionary<string, object?>? before = null, List<FieldError>? unavailable = null)
    {
        foreach (var field in entity.Fields.Where(f => f.Type == FieldType.Ref && f != entity.OwnerField))
        {
            if (!values.TryGetValue(field.Name, out var value) || RefKey(field, value) is not { } id) continue;
            var target = Target(field);
            if (!Reachable(scope, target, id))
                errors.Add(new FieldError(field.Name, "reference", $"{target.Label.Text} {Text(id)} does not exist."));
            else if (Changed(field, before, id) && Unavailable(scope, field, id) is { } refused)
                (unavailable ?? errors).Add(refused);
        }
    }

    private void CheckReferences(SaveScope scope, EntityDef entity, ValidationResult validation, List<FieldError> errors,
        IReadOnlyDictionary<string, object?>? before = null) =>
        CheckReferences(scope, entity, validation.Values, errors, before);

    /// <summary>True when the reference <paramref name="field"/> is set to <paramref name="id"/> by this write: there is no
    /// stored record (<paramref name="before"/> null), or it holds another target (or none).</summary>
    internal static bool Changed(FieldDef field, IReadOnlyDictionary<string, object?>? before, RecordKey id) =>
        before is null || !Equals(RefKey(field, before.GetValueOrDefault(field.Name)), id);

    /// <summary>The key of a stored or proposed value of the reference <paramref name="reference"/> (a <see cref="RefValue"/>, or the raw
    /// value: a long for an integer target, the text for a uuid or string one); null when empty.</summary>
    internal static RecordKey? RefKey(FieldDef reference, object? value) => value switch
    {
        RefValue r => r.Id,
        RecordKey k => k,
        long or int or string => KeyValues.KeyOf(reference.Target?.KeyType ?? KeyType.Int, value),
        _ => null,
    };

    /// <summary>The id of a stored or proposed reference value to an integer-keyed target (a <see cref="RefValue"/> or an id); null when
    /// empty. <c>AggregateWriter</c> still reads child references with it (group 12); a uuid or string key throws there.</summary>
    internal static long? RefId(object? value) => value switch
    {
        RefValue r => r.Id,
        long l => l,
        int i => i,
        _ => null,
    };

    /// <summary>
    /// D6: the <c>reference</c> error "&lt;Target&gt; &lt;id&gt; is not available." when <paramref name="field"/> has a
    /// <c>refWhen</c> that the live target <paramref name="id"/> does not meet (evaluated in SQL in the save transaction);
    /// null otherwise. Trusted platform writes are checked too: the condition is a business check, not a permission.
    /// </summary>
    internal FieldError? Unavailable(SaveScope scope, FieldDef field, RecordKey id)
    {
        if (field.RefWhen is not { } condition) return null;
        var target = Target(field);
        return Matches(scope.Connection, scope.Transaction, target, id, condition) ? null
            : new FieldError(field.Name, "reference", $"{target.Label.Text} {Text(id)} is not available.");
    }

    /// <summary>True when an update of <paramref name="entity"/> needs the stored record to tell which references change
    /// (a reference with <c>refWhen</c>, or a snapshot field).</summary>
    internal static bool NeedsBefore(EntityDef entity) => entity.Fields.Any(f => f.RefWhen is not null || f.IsSnapshot);

    /// <summary>True when <paramref name="value"/> (an id, a <see cref="RefValue"/> or null) is another target than the
    /// reference holds in <paramref name="before"/> (always, without a stored record).</summary>
    internal static bool ChangedValue(FieldDef field, IReadOnlyDictionary<string, object?>? before, object? value) =>
        before is null || !Equals(RefKey(field, before.GetValueOrDefault(field.Name)), RefKey(field, value));

    /// <summary>
    /// D4: in a trusted platform scope, the snapshot values <paramref name="submission"/>'s root body sends (not null)
    /// are taken out of it, so the read-only check does not refuse them, and checked with their fields' rules (errors to
    /// <paramref name="errors"/>). Outside such a scope nothing is taken, and the field rules report <c>readOnly</c>.
    /// </summary>
    private Dictionary<string, object?> TrustedSnapshots(SaveScope scope, EntityDef entity, ref AggregateSubmission submission, List<FieldError> errors)
    {
        if (scope.PlatformOrigin is null) return new(StringComparer.Ordinal);
        var body = submission.RootBody;
        var values = TakeSnapshots(entity, ref body, errors);
        submission = submission with { RootBody = body };
        return values;
    }

    /// <summary>The snapshot values <paramref name="body"/> sends (not null), taken out of it and checked with the rules
    /// of their fields (as writable fields); errors go to <paramref name="errors"/>. For trusted platform code only.</summary>
    internal Dictionary<string, object?> TakeSnapshots(EntityDef entity, ref JsonElement body, List<FieldError> errors)
    {
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (body.ValueKind != JsonValueKind.Object || !SnapshotReader.Has(entity)) return values;
        var snapshots = entity.Fields.Where(f => f.IsSnapshot).ToDictionary(f => f.Name, StringComparer.Ordinal);
        if (!body.EnumerateObject().Any(p => snapshots.ContainsKey(p.Name))) return values;
        var rest = new JsonObject();
        var taken = new JsonObject();
        foreach (var p in body.EnumerateObject())
        {
            if (!snapshots.ContainsKey(p.Name)) rest[p.Name] = JsonNode.Parse(p.Value.GetRawText());
            else if (p.Value.ValueKind != JsonValueKind.Null) taken[p.Name] = JsonNode.Parse(p.Value.GetRawText());
        }
        body = JsonSerializer.SerializeToElement(rest);
        var fields = snapshots.Values.Where(f => taken.ContainsKey(f.Name)).Select(Writable).ToList();
        var check = FieldRules.ValidateFields(fields, JsonSerializer.SerializeToElement(taken), entity.Label.Text);
        errors.AddRange(check.Errors);
        foreach (var (name, value) in check.Values) values[name] = value;
        return values;
    }

    /// <summary>
    /// D3 and D4: <paramref name="validation"/> with the snapshot values of every reference this write sets or changes
    /// (against <paramref name="before"/>, the stored record of an update; every reference on create): a value trusted
    /// code sent (<paramref name="trusted"/>) per field, else the copy, read with one statement per reference (null for a
    /// null reference). A trusted value for a reference that does not change must equal the stored one, else it is a
    /// <c>readOnly</c> error. Without snapshot fields the validation is returned as is.
    /// </summary>
    private ValidationResult WithSnapshots(SaveScope scope, EntityDef entity, ValidationResult validation,
        IReadOnlyDictionary<string, object?>? before, IReadOnlyDictionary<string, object?> trusted, List<FieldError> errors)
    {
        if (!SnapshotReader.Has(entity)) return validation;
        var values = new Dictionary<string, object?>(validation.Values, StringComparer.Ordinal);
        foreach (var reference in entity.Fields.Where(f => f.Type == FieldType.Ref))
        {
            var snapshots = SnapshotReader.Of(entity, reference);
            if (snapshots.Count == 0) continue;
            // A reference kept by readonlyWhen is not in the values: it does not change.
            var set = values.TryGetValue(reference.Name, out var value) && ChangedValue(reference, before, value);
            if (!set)
            {
                foreach (var s in snapshots.Where(s => trusted.ContainsKey(s.Name)))
                    if (!SameStored(entity, s, trusted[s.Name], before?.GetValueOrDefault(s.Name)))
                        errors.Add(new FieldError(s.Name, "readOnly", Unchanged(s, reference)));
                continue;
            }
            var copied = RefKey(reference, value) is { } id
                ? Snapshots.Read(scope.Connection, scope.Transaction, entity, reference, new[] { id }).GetValueOrDefault(id)
                : null;
            foreach (var s in snapshots)
                values[s.Name] = trusted.TryGetValue(s.Name, out var given) ? given : copied?.GetValueOrDefault(s.Name);
        }
        return validation with { Values = values };
    }

    /// <summary>The message of a snapshot value that trusted code changes without changing its reference (D4).</summary>
    internal static string Unchanged(FieldDef snapshot, FieldDef reference) =>
        $"'{snapshot.Name}' is a snapshot of {snapshot.Snapshot!.Path}; it is copied when {reference.Name} is set, and {reference.Name} did not change.";

    /// <summary>True when two values of <paramref name="field"/> are equal in storage form.</summary>
    internal bool SameStored(EntityDef entity, FieldDef field, object? a, object? b) =>
        Equals(dialect.Values.ToDb(field, a), dialect.Values.ToDb(field, b));

    /// <summary>
    /// True when a reference submitted in <paramref name="scope"/> may point at the record <paramref name="id"/> of
    /// <paramref name="target"/> (add-record-ownership D5): the record is live and, outside a trusted platform scope, one
    /// the caller owns when the target has an ownership. Row filters do not apply.
    /// </summary>
    internal bool Reachable(SaveScope scope, EntityDef target, RecordKey id) =>
        scope.PlatformOrigin is null && Karu.Data.RowFilters.Ownership.For(model, target, scope.Caller) is { } owned
            ? Matches(scope.Connection, scope.Transaction, target, id, owned)
            : Exists(scope.Connection, scope.Transaction, target, id);

    /// <summary>
    /// The owner value of a create (add-record-ownership D4); null when <paramref name="entity"/> has no owner field.
    /// In a trusted platform scope an owner in the body is taken (and removed from <paramref name="submission"/>, so the
    /// read-only check does not refuse it) after the field's rules; otherwise the caller's identity, and a body that sends
    /// the owner keeps it, so the field rules report <c>readOnly</c>. No identity is a <c>required</c> error.
    /// </summary>
    private (FieldDef Field, object? Value, FieldError? Error)? Owner(SaveScope scope, EntityDef entity, ref AggregateSubmission submission)
    {
        if (entity.Ownership?.Field is not { } name) return null;
        var field = entity.Field(name)!;
        var body = submission.RootBody;
        if (scope.PlatformOrigin is not null && body.ValueKind == JsonValueKind.Object && body.TryGetProperty(name, out var sent)
            && sent.ValueKind != JsonValueKind.Null)
        {
            var rest = new JsonObject();
            foreach (var p in body.EnumerateObject())
                if (p.Name != name) rest[p.Name] = JsonNode.Parse(p.Value.GetRawText());
            submission = submission with { RootBody = JsonSerializer.SerializeToElement(rest) };
            var check = FieldRules.ValidateFields([Writable(field)], JsonSerializer.SerializeToElement(new JsonObject { [name] = JsonNode.Parse(sent.GetRawText()) }),
                entity.Label.Text);
            return check.IsValid ? (field, check.Values[name], null) : (field, null, check.Errors[0]);
        }
        return Karu.Data.RowFilters.Ownership.Identity(scope.Caller) is { } identity
            ? (field, identity, null)
            : (field, null, new FieldError(name, "required", $"Sign in to create {Article(entity.Label.Text)}."));
    }

    private static string Article(string label) => ("aeiouAEIOU".Contains(label[0]) ? "an " : "a ") + label;

    private Dictionary<string, object?> Stored(EntityDef entity, ValidationResult validation) =>
        Expand(entity, validation.Values);

    /// <summary>
    /// The write values in storage form: a scalar field stays under its name, a value field becomes one entry per part
    /// keyed by its storage name (<c>billing.city</c>, which the write builders map to <c>billing_city</c>); a null
    /// value field writes every part as NULL. A whole value-field key never reaches a builder.
    /// </summary>
    internal Dictionary<string, object?> Expand(EntityDef entity, IReadOnlyDictionary<string, object?> values)
    {
        var stored = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (name, value) in values)
        {
            var field = entity.Field(name)!;
            if (field.Type != FieldType.Value) { stored[name] = dialect.Values.ToDb(field, value); continue; }
            var parts = value as IReadOnlyDictionary<string, object?>;
            foreach (var part in field.Parts)
                stored[field.StorageName(part)] = dialect.Values.ToDb(part, parts is not null && parts.TryGetValue(part.Name, out var v) ? v : null);
        }
        return stored;
    }

    /// <summary>
    /// D8 step 2, create: the validated values plus defaults, id null, every reference resolved to a
    /// <see cref="RefValue"/> with its display text (read in <paramref name="tx"/>).
    /// </summary>
    private Dictionary<string, object?> ProposedForCreate(DbConnection connection, DbTransaction tx, EntityDef entity, ValidationResult validation)
    {
        var proposed = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (entity.Key.Parts.Count == 1) proposed[entity.Id.Name] = null;
        foreach (var (name, value) in validation.Values) proposed[name] = value;
        return WithReferences(connection, tx, entity, proposed);
    }

    /// <summary>
    /// D8 step 2, update: the stored record read in <paramref name="tx"/> (so the state fields and the other read-only
    /// fields keep their stored values) overlaid with the validated values, references resolved.
    /// </summary>
    private Dictionary<string, object?> ProposedForUpdate(DbConnection connection, DbTransaction tx, EntityDef entity, RecordKey id, ValidationResult validation) =>
        Proposed(connection, tx, entity, id, validation.Values);

    /// <summary>D8 step 2, command: the stored record overlaid with the <c>sets</c> values and the transition target.</summary>
    private Dictionary<string, object?> ProposedForCommand(DbConnection connection, DbTransaction tx, EntityDef entity, RecordKey id, IReadOnlyDictionary<string, object?> values) =>
        Proposed(connection, tx, entity, id, values);

    private Dictionary<string, object?> Proposed(DbConnection connection, DbTransaction tx, EntityDef entity, RecordKey id, IReadOnlyDictionary<string, object?> values)
    {
        var current = Reader.Read(connection, tx, entity, id)
            ?? throw new InvalidOperationException($"{entity.Name} {id} is not live inside its own save transaction.");
        var proposed = new Dictionary<string, object?>(current, StringComparer.Ordinal);
        foreach (var (name, value) in values) proposed[name] = value;
        return WithReferences(connection, tx, entity, proposed);
    }

    /// <summary>Each reference given as an id becomes a <see cref="RefValue"/> with the target's display text.</summary>
    private Dictionary<string, object?> WithReferences(DbConnection connection, DbTransaction tx, EntityDef entity, Dictionary<string, object?> values)
    {
        foreach (var field in entity.Fields.Where(f => f.Type == FieldType.Ref))
            if (values.TryGetValue(field.Name, out var value) && value is not RefValue && RefKey(field, value) is { } refId)
                values[field.Name] = new RefValue(refId, Reader.Display(connection, tx, Target(field), refId));
        return values;
    }

    /// <summary>
    /// D8 step 4: runs <paramref name="rules"/> (in order) on <paramref name="proposed"/> with every computed field
    /// calculated and returns their <c>rule</c> errors in rule order. No invoker call when <paramref name="rules"/> is empty.
    /// </summary>
    private List<FieldError> CheckRules(EntityDef entity, IReadOnlyList<string> rules,
        IReadOnlyDictionary<string, object?> proposed, IReadOnlyDictionary<string, object?> calculated) =>
        rules.Count == 0 ? [] : Rules.Check(rules, Calculations.ForRules(entity, proposed, calculated));

    /// <summary>D8 step 3: the stored calculations of <paramref name="proposed"/>, which join it (so it is the record as
    /// written, for the handler step and the events) and the write values <paramref name="write"/> (in storage form).</summary>
    private Dictionary<string, object?> StoredCalculations(EntityDef entity, Dictionary<string, object?> proposed, Dictionary<string, object?> write)
    {
        var calculated = Calculations.Stored(entity, proposed);
        foreach (var (name, value) in calculated) proposed[name] = value;
        AddStored(entity, write, calculated);
        return calculated;
    }

    /// <summary>D8 step 5: the calculated stored values join the write values, in storage form.</summary>
    private void AddStored(EntityDef entity, Dictionary<string, object?> write, IReadOnlyDictionary<string, object?> calculated)
    {
        foreach (var (name, value) in calculated) write[name] = dialect.Values.ToDb(entity.Field(name)!, value);
    }

    /// <summary>
    /// D5: for each field with <c>requiredWhen</c>, in field order, a <c>required</c> error when the condition holds on
    /// <paramref name="proposed"/> (the record as it would be stored) and the field is empty there. Value parts are asked
    /// as <c>billing.city</c>, a reference as its id. Empty (no query, no allocation of note) for an entity without the keyword.
    /// </summary>
    internal static List<FieldError> RequiredWhenErrors(EntityDef entity, IReadOnlyDictionary<string, object?> proposed)
    {
        var errors = new List<FieldError>();
        foreach (var field in entity.Fields)
        {
            if (field.RequiredWhen is not { } condition) continue;
            if (proposed.TryGetValue(field.Name, out var value) && value is not null) continue;
            if (ConditionEvaluator.Holds(condition, path => ConditionValue(entity, proposed, path)))
                errors.Add(new FieldError(field.Name, "required", $"{field.Label.Text} is required."));
        }
        return errors;
    }

    /// <summary>A path of a requiredWhen condition on a proposed record as the evaluator wants it: null when empty,
    /// int as long, a reference as its id, a value part by <c>field.part</c>.</summary>
    private static object? ConditionValue(EntityDef entity, IReadOnlyDictionary<string, object?> proposed, string path)
    {
        object? value;
        var dot = path.IndexOf('.');
        if (dot < 0) proposed.TryGetValue(path, out value);
        else
        {
            proposed.TryGetValue(path[..dot], out var whole);
            value = whole is IReadOnlyDictionary<string, object?> parts && parts.TryGetValue(path[(dot + 1)..], out var part) ? part : null;
        }
        return value switch
        {
            RefValue r => KeyValues.ToJson(r.Id),
            int i => (long)i,
            _ => value,
        };
    }

    /// <summary>D6: the fields of <paramref name="entity"/> whose <c>readonlyWhen</c> holds on the stored record
    /// <paramref name="id"/> now, in field order (one query per condition); empty without querying when no field has one.</summary>
    internal List<FieldDef> ReadOnlyFields(DbConnection connection, DbTransaction tx, EntityDef entity, RecordKey id) =>
        entity.Fields.Where(f => f.ReadonlyWhen is { } c && Matches(connection, tx, entity, id, c)).ToList();

    /// <summary>
    /// D6: the <c>notAvailable</c> error of the first field of <paramref name="kept"/> that <paramref name="body"/> sends
    /// with a value different from the stored one (storage form, value fields part by part; a value that fails the
    /// field rules counts as different). A field left out of the body, or sent as stored, is not refused.
    /// </summary>
    private FieldError? FieldReadOnlyRefusal(DbConnection connection, DbTransaction tx, EntityDef entity, RecordKey id,
        IReadOnlyList<FieldDef> kept, JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object) return null;
        Record? stored = null;
        foreach (var field in kept)
        {
            if (!body.TryGetProperty(field.Name, out var sent)) continue;
            var check = FieldRules.ValidateFields([field], JsonSerializer.SerializeToElement(new JsonObject { [field.Name] = JsonNode.Parse(sent.GetRawText()) }),
                entity.Label.Text);
            var differs = !check.IsValid;
            if (!differs)
            {
                stored ??= Reader.Read(connection, tx, entity, id)
                    ?? throw new InvalidOperationException($"{entity.Name} {id} is not live inside its own save transaction.");
                var was = new Dictionary<string, object?> { [field.Name] = stored.TryGetValue(field.Name, out var v) ? (v is RefValue r ? KeyValues.ToJson(r.Id) : v) : null };
                var now = new Dictionary<string, object?> { [field.Name] = check.Values.TryGetValue(field.Name, out var w) ? w : null };
                var (a, b) = (Expand(entity, was), Expand(entity, now));
                differs = a.Count != b.Count || a.Any(kv => !b.TryGetValue(kv.Key, out var other) || !Equals(kv.Value, other));
            }
            if (!differs) continue;
            var display = Reader.Display(connection, tx, entity, id);
            return new FieldError(field.Name, "notAvailable", $"{field.Label.Text} of {entity.Label.Text} {display} cannot be changed now.");
        }
        return null;
    }

    private bool Exists(DbConnection connection, DbTransaction tx, EntityDef entity, RecordKey id)
    {
        var count = dialect.QueryCompiler.Compile(QueryResolver.ExistsKey(entity, id, dialect.Values)).Count;
        return Convert.ToInt64(connection.ExecuteScalar(count.Sql, Params(count), tx), Inv) > 0;
    }

    /// <summary>True when the live record <paramref name="id"/> satisfies <paramref name="condition"/> (QueryResolver.Matching).</summary>
    internal bool Matches(DbConnection connection, DbTransaction tx, EntityDef entity, RecordKey id, ConditionDef condition)
    {
        var count = dialect.QueryCompiler.Compile(QueryResolver.MatchingKeys(model, entity, [id], condition, dialect.Values)).Count;
        return Convert.ToInt64(connection.ExecuteScalar(count.Sql, Params(count), tx), Inv) > 0;
    }

    /// <summary>The <c>notAvailable</c> error of a refused standard action (design D6).</summary>
    private static FieldError StandardNotAvailable(string action, EntityDef entity, RecordKey id) =>
        new(null, "notAvailable", $"{action} is not available for {entity.Label.Text} {Text(id)}.");

    /// <summary><c>"&lt;Command label&gt; is not available for &lt;Entity label&gt; &lt;id&gt; in state &lt;current&gt;."</c>,
    /// the state read in the same transaction. The state field is the transition's, else the entity's first state
    /// machine's; without one the message ends after the id.</summary>
    private FieldError CommandNotAvailable(DbConnection connection, DbTransaction tx, CommandDef command, EntityDef entity, RecordKey id)
    {
        var stateField = command.Transition?.Field ?? entity.StateMachines.FirstOrDefault()?.Field;
        var message = $"{command.Label.Text} is not available for {entity.Label.Text} {Text(id)}";
        if (stateField is not null && CurrentValue(connection, tx, entity, id, stateField) is { } state)
            message += $" in state {state}";
        return new FieldError(null, "notAvailable", message + ".");
    }

    private string? CurrentValue(DbConnection connection, DbTransaction tx, EntityDef entity, RecordKey id, string field)
    {
        var compiled = dialect.QueryCompiler.Compile(QueryResolver.ByKey(model, entity, id, null, dialect.Values));
        var row = RecordReader.Query(connection, compiled.Data, tx).FirstOrDefault();
        if (row is null) return null;
        foreach (var (resolved, stored) in compiled.Values(row))
            if (resolved.DisplayOf is null && resolved.Path == field)
                return Text(dialect.Values.FromDb(resolved.Field, stored));
        return null;
    }

    private static List<FieldError> CommandNotFound(EntityDef entity, RecordKey id) =>
        [new FieldError(null, "notFound", $"{entity.Label.Text} {Text(id)} was not found.")];

    private static WriteOutcome NotFound() => WriteOutcome.Failed(WriteStatus.NotFound, []);

    private static WriteOutcome Invalid(IReadOnlyList<FieldError> errors) => WriteOutcome.Failed(WriteStatus.Invalid, errors);

    /// <summary>Errors sorted by field order (stable); errors on no field or an unknown key go last.</summary>
    /// <summary>The errors of a collection (<c>addresses</c>, <c>addresses[1].label</c>) rank after every field, in
    /// <paramref name="collections"/> order.</summary>
    internal static List<FieldError> InFieldOrder(IReadOnlyList<FieldDef> fields, List<FieldError> errors,
        IReadOnlyList<ChildCollectionDef>? collections = null)
    {
        var rank = fields.Select((f, i) => (f.Name, i)).ToDictionary(x => x.Name, x => x.i, StringComparer.Ordinal);
        if (collections is not null)
            for (var c = 0; c < collections.Count; c++) rank.TryAdd(collections[c].Name, fields.Count + c);
        return errors.Select((e, i) => (e, i))
            .OrderBy(x => x.e.Field is { } f && rank.TryGetValue(f.Split('.', '[')[0], out var r) ? r : int.MaxValue)
            .ThenBy(x => x.i)
            .Select(x => x.e).ToList();
    }

    private EntityDef Target(FieldDef reference) =>
        model.FindEntity(reference.Target!.QualifiedName)
        ?? throw new InvalidOperationException($"Unknown entity '{reference.Target.QualifiedName}'.");

    private static JsonElement EmptyObject() => JsonDocument.Parse("{}").RootElement;

    private static string? Text(object? value) => RecordReader.Text(value);

    private static DynamicParameters Params(CompiledSql sql) => RecordReader.Params(sql);
}
