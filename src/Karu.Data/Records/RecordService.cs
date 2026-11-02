using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Data.Records;

/// <summary>
/// List, read, create, update and delete records, run named queries and lookups for any entity of <paramref name="model"/>:
/// resolver → compiler → Dapper → value conversion (design §8, D4).
/// <para>With computed fields (add-extension-sdk D8, D9) the <paramref name="extensions"/> invoker calculates stored
/// fields on every save, in the save's transaction, and fields that are not stored on every read (get, list and the
/// read-backs of create and update). An entity with computed fields and no invoker throws
/// <see cref="InvalidOperationException"/> from <see cref="List"/>, <see cref="Get(EntityDef, long)"/>,
/// <see cref="Create"/> and <see cref="Update"/>. A failing calculation throws <see cref="ExtensionFailedException"/>
/// and nothing is written.</para>
/// <para>With rules (D8 step 4), create and update then run the entity's rules and those of its explicit
/// <c>kind: create</c> or <c>kind: update</c> command on the record as it would be stored; their <c>rule</c> errors
/// return in rule order and nothing is written. An entity with rules and no invoker throws
/// <see cref="InvalidOperationException"/> like one with computed fields.</para>
/// </summary>
public sealed class RecordService(IDialectProvider dialect, AppModel model, IExtensionInvoker? extensions = null)
{
    private readonly RecordCalculations _calculations = new(extensions);
    private readonly RecordRules _rules = new(extensions);

    /// <summary>The calculation steps for this service's invoker (shared with <c>CommandService</c> and the rules).</summary>
    internal RecordCalculations Calculations => _calculations;

    /// <summary>The rule step for this service's invoker (shared with <c>CommandService</c>).</summary>
    internal RecordRules Rules => _rules;

    public ListResult List(EntityDef entity, ListRequest request)
    {
        _calculations.Require(entity);
        var resolution = QueryResolver.ListQuery(model, entity, request);
        if (!resolution.IsValid)
            return new ListResult([], 0, resolution.Page, resolution.Size, Errors(resolution));

        var (rows, total, compiled) = Run(resolution.Query!);
        var items = rows.Select(r => Calculated(entity, ToRecord(entity, compiled, r))).ToList();
        return new ListResult(items, total, resolution.Page, resolution.Size, []);
    }

    /// <summary>A named query (named-queries spec): rows keyed by path, a reference as <see cref="RefValue"/>.</summary>
    public QueryResult Query(QueryDef query, ListRequest request)
    {
        var resolution = QueryResolver.NamedQuery(model, query, request, dialect.Values);
        if (!resolution.IsValid)
            return new QueryResult([], 0, resolution.Page, resolution.Size, Errors(resolution));

        var (rows, total, compiled) = Run(resolution.Query!);
        var items = rows.Select(r => ToQueryRow(compiled, r)).ToList();
        return new QueryResult(items, total, resolution.Page, resolution.Size, []);
    }

    /// <summary>Live records of <paramref name="entity"/> for a picker (entity-references spec, Lookup endpoint).</summary>
    public LookupResult Lookup(EntityDef entity, string? q, string? size)
    {
        var resolution = QueryResolver.Lookup(entity, q, size);
        if (!resolution.IsValid) return new LookupResult([], 0, Errors(resolution));

        var (rows, total, compiled) = Run(resolution.Query!);
        var items = new List<RefValue>();
        foreach (var row in rows)
        {
            long id = 0;
            string? display = null;
            foreach (var (field, stored) in compiled.Values(row))
            {
                if (field.DisplayOf is null) id = (long)dialect.Values.FromDb(field.Field, stored)!;
                else display = Text(dialect.Values.FromDb(field.Field, stored));
            }
            items.Add(new RefValue(id, display ?? Text(id)!));
        }
        return new LookupResult(items, total, []);
    }

    /// <summary>
    /// Validate and insert one record. A field with a <c>default</c> that the body leaves out (every state field, which
    /// the body may not contain) starts at its default (design D6).
    /// </summary>
    public CreateResult Create(EntityDef entity, JsonElement body)
    {
        var rules = RecordRules.ForCreate(model, entity);
        _calculations.Require(entity, rules);
        var validation = WithDefaults(entity, body, FieldRules.Validate(entity, body));
        var errors = validation.Errors.ToList();

        using var connection = dialect.Connections.Open();
        using var tx = connection.BeginTransaction();

        // Reference checks run inside the insert transaction and join the other field errors (design D4).
        CheckReferences(connection, tx, entity, validation, errors);
        if (errors.Count > 0)
        {
            tx.Rollback();
            return new CreateResult(null, InFieldOrder(entity, errors));
        }

        var stored = Stored(entity, validation);
        if (RecordCalculations.HasStored(entity) || rules.Count > 0)
        {
            // D8 steps 2, 3 and 5: the proposed record (id null), its stored calculations, written with the record.
            var proposed = ProposedForCreate(connection, tx, entity, validation);
            var calculated = _calculations.Stored(entity, proposed);
            AddStored(entity, stored, calculated);

            // D8 step 4: the entity's rules, then the explicit create command's, on every field; errors in rule order.
            var ruleErrors = CheckRules(entity, rules, proposed, calculated);
            if (ruleErrors.Count > 0)
            {
                tx.Rollback();
                return new CreateResult(null, ruleErrors);
            }
        }
        var insert = dialect.Writes.Insert(entity, stored);
        long newId;
        try
        {
            newId = Convert.ToInt64(connection.ExecuteScalar(insert.Sql, Params(insert), tx), CultureInfo.InvariantCulture);
            tx.Commit();
        }
        catch (DbException ex) when (dialect.Errors.TryMapUnique(ex, entity) is { } fieldName)
        {
            tx.Rollback();
            return new CreateResult(null, [Unique(entity, fieldName)]);
        }

        var record = Get(connection, entity, newId) ?? throw new InvalidOperationException($"Created {entity.Name} {newId} could not be read back.");
        return new CreateResult(record, []);
    }

    /// <summary>The live record <paramref name="id"/> of <paramref name="entity"/>, or null when it is missing or soft-deleted.</summary>
    public Record? Get(EntityDef entity, long id)
    {
        _calculations.Require(entity);
        using var connection = dialect.Connections.Open();
        return Get(connection, entity, id);
    }

    /// <summary>
    /// Replace every declared field of the live record <paramref name="id"/> except its state fields with the create
    /// rules: a field left out is null, and <c>required</c> still applies (design D6). A state field in the body is a
    /// <c>readOnly</c> error, and the stored state is kept. When the entity's <c>readonlyWhen</c> holds for the record,
    /// or an explicit <c>kind: update</c> command's <c>availableWhen</c> does not, the result is
    /// <see cref="UpdateResult.NotAvailable"/>. Validation, the live check, the availability check, reference checks,
    /// the write and the unique mapping share one transaction; nothing is written unless the result is valid.
    /// </summary>
    public UpdateResult Update(EntityDef entity, long id, JsonElement body)
    {
        var rules = RecordRules.ForUpdate(model, entity);
        _calculations.Require(entity, rules);
        var validation = FieldRules.Validate(entity, body);
        var errors = validation.Errors.ToList();

        using var connection = dialect.Connections.Open();
        using var tx = connection.BeginTransaction();

        var live = dialect.QueryCompiler.Compile(QueryResolver.Exists(entity, id)).Count;
        if (Convert.ToInt64(connection.ExecuteScalar(live.Sql, Params(live), tx), CultureInfo.InvariantCulture) == 0)
        {
            tx.Rollback();
            return UpdateResult.Missing;
        }

        // readonlyWhen and the explicit update availableWhen, with the same builder as _actions (design D6, D8).
        if (ActionConditions.Update(model, entity) is { } condition && !Matches(connection, tx, entity, id, condition))
        {
            tx.Rollback();
            return UpdateResult.Refused(NotAvailable("Update", entity, id));
        }

        CheckReferences(connection, tx, entity, validation, errors);
        if (errors.Count > 0)
        {
            tx.Rollback();
            return new UpdateResult(null, InFieldOrder(entity, errors), false);
        }

        var stored = Stored(entity, validation);
        if (RecordCalculations.HasStored(entity) || rules.Count > 0)
        {
            var proposed = ProposedForUpdate(connection, tx, entity, id, validation);
            var calculated = _calculations.Stored(entity, proposed);
            AddStored(entity, stored, calculated);

            // D8 step 4: the entity's rules, then the explicit update command's.
            var ruleErrors = CheckRules(entity, rules, proposed, calculated);
            if (ruleErrors.Count > 0)
            {
                tx.Rollback();
                return new UpdateResult(null, ruleErrors, false);
            }
        }
        var update = dialect.Writes.Update(entity, id, stored);
        try
        {
            if (connection.Execute(update.Sql, Params(update), tx) == 0)
            {
                tx.Rollback();
                return UpdateResult.Missing;
            }
            tx.Commit();
        }
        catch (DbException ex) when (dialect.Errors.TryMapUnique(ex, entity) is { } fieldName)
        {
            tx.Rollback();
            return new UpdateResult(null, [Unique(entity, fieldName)], false);
        }

        var record = Get(connection, entity, id) ?? throw new InvalidOperationException($"Updated {entity.Name} {id} could not be read back.");
        return new UpdateResult(record, [], false);
    }

    /// <summary>
    /// Soft-delete the live record <paramref name="id"/> (design D6), in one transaction: the live check
    /// (<see cref="DeleteStatus.Missing"/>), an explicit <c>kind: delete</c> command's <c>availableWhen</c>
    /// (<see cref="DeleteStatus.NotAvailable"/>), the live records of every entity that reference it through a reference
    /// field, a self reference by the same id left out (<see cref="DeleteStatus.Referenced"/>, one error per referencing
    /// entity in model order), then <c>deleted_at</c> = now (UTC, truncated to milliseconds). Nothing is written unless
    /// the result is <see cref="DeleteStatus.Deleted"/>.
    /// </summary>
    public DeleteResult Delete(EntityDef entity, long id)
    {
        using var connection = dialect.Connections.Open();
        using var tx = connection.BeginTransaction();

        var live = dialect.QueryCompiler.Compile(QueryResolver.Exists(entity, id)).Count;
        if (Convert.ToInt64(connection.ExecuteScalar(live.Sql, Params(live), tx), CultureInfo.InvariantCulture) == 0)
        {
            tx.Rollback();
            return DeleteResult.Missing;
        }

        if (ActionConditions.Delete(model, entity) is { } condition && !Matches(connection, tx, entity, id, condition))
        {
            tx.Rollback();
            return new DeleteResult(DeleteStatus.NotAvailable, [NotAvailable("Delete", entity, id)]);
        }

        var referenced = new List<FieldError>();
        string? display = null;
        foreach (var referencing in model.Entities)
        {
            long count = 0;
            foreach (var field in referencing.Fields.Where(f => f.Type == FieldType.Ref && f.Target!.QualifiedName == entity.QualifiedName))
            {
                var sql = dialect.QueryCompiler.Compile(QueryResolver.ReferencedBy(referencing, field, id)).Count;
                count += Convert.ToInt64(connection.ExecuteScalar(sql.Sql, Params(sql), tx), CultureInfo.InvariantCulture);
            }
            if (count == 0) continue;
            display ??= Display(connection, tx, entity, id);
            referenced.Add(new FieldError(null, "referenced",
                $"{entity.Label.Text} {display} is used by {Text(count)} {Naming.Plural(referencing.Label.Text)}."));
        }
        if (referenced.Count > 0)
        {
            tx.Rollback();
            return new DeleteResult(DeleteStatus.Referenced, referenced);
        }

        var now = DateTime.UtcNow;
        var deletedAt = new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);
        var delete = dialect.Writes.SoftDelete(entity, id, dialect.Values.ToDb(entity.DeletedAt, deletedAt)!);
        if (connection.Execute(delete.Sql, Params(delete), tx) == 0)
        {
            tx.Rollback();
            return DeleteResult.Missing;
        }
        tx.Commit();
        return DeleteResult.Deleted;
    }

    /// <summary>True when the live record <paramref name="id"/> satisfies <paramref name="condition"/> (QueryResolver.Matching).</summary>
    private bool Matches(DbConnection connection, DbTransaction tx, EntityDef entity, long id, ConditionDef condition)
    {
        var count = dialect.QueryCompiler.Compile(QueryResolver.Matching(model, entity, [id], condition, dialect.Values)).Count;
        return Convert.ToInt64(connection.ExecuteScalar(count.Sql, Params(count), tx), CultureInfo.InvariantCulture) > 0;
    }

    /// <summary>The <c>notAvailable</c> error of a refused standard action (design D6).</summary>
    private static FieldError NotAvailable(string action, EntityDef entity, long id) =>
        new(null, "notAvailable", $"{action} is not available for {entity.Label.Text} {Text(id)}.");

    /// <summary>The display text of the live record <paramref name="id"/>, read in <paramref name="tx"/>; its id when the
    /// entity displays its id or the value is null.</summary>
    private string Display(DbConnection connection, DbTransaction tx, EntityDef entity, long id)
    {
        var compiled = dialect.QueryCompiler.Compile(QueryResolver.ById(model, entity, id));
        var row = Query(connection, compiled.Data, tx).FirstOrDefault();
        var value = row is null ? null : ToRecord(entity, compiled, row)[entity.DisplayField.Name];
        return Text(value is RefValue r ? r.Display : value) ?? Text(id)!;
    }

    /// <summary>
    /// Create rule for defaults (design D6): each field with a <c>default</c> that <paramref name="body"/> leaves out
    /// takes the default, and its <c>required</c> error is dropped. Without such fields the validation is returned as is.
    /// </summary>
    private static ValidationResult WithDefaults(EntityDef entity, JsonElement body, ValidationResult validation)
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

    /// <summary>A <c>reference</c> error for each reference value whose target has no live record.</summary>
    private void CheckReferences(DbConnection connection, DbTransaction tx, EntityDef entity, ValidationResult validation, List<FieldError> errors)
    {
        foreach (var field in entity.Fields.Where(f => f.Type == FieldType.Ref))
        {
            if (!validation.Values.TryGetValue(field.Name, out var value) || value is not long id) continue;
            var target = Target(field);
            var exists = dialect.QueryCompiler.Compile(QueryResolver.Exists(target, id)).Count;
            if (Convert.ToInt64(connection.ExecuteScalar(exists.Sql, Params(exists), tx), CultureInfo.InvariantCulture) == 0)
                errors.Add(new FieldError(field.Name, "reference", $"{target.Label.Text} {Text(id)} does not exist."));
        }
    }

    private Dictionary<string, object?> Stored(EntityDef entity, ValidationResult validation) =>
        validation.Values.ToDictionary(kv => kv.Key, kv => dialect.Values.ToDb(entity.Field(kv.Key)!, kv.Value));

    private static FieldError Unique(EntityDef entity, string fieldName)
    {
        var label = entity.Field(fieldName)?.Label.Text ?? fieldName;
        return new FieldError(fieldName, "unique", $"{label} is already used.");
    }

    private EntityDef Target(FieldDef reference) =>
        model.FindEntity(reference.Target!.QualifiedName)
        ?? throw new InvalidOperationException($"Unknown entity '{reference.Target.QualifiedName}'.");

    /// <summary>Errors sorted by the entity's field order (stable); errors on no field or an unknown field go last.</summary>
    private static List<FieldError> InFieldOrder(EntityDef entity, List<FieldError> errors)
    {
        var rank = entity.Fields.Select((f, i) => (f.Name, i)).ToDictionary(x => x.Name, x => x.i, StringComparer.Ordinal);
        return errors.Select((e, i) => (e, i))
            .OrderBy(x => x.e.Field is { } f && rank.TryGetValue(f, out var r) ? r : int.MaxValue)
            .ThenBy(x => x.i)
            .Select(x => x.e).ToList();
    }

    private Record? Get(DbConnection connection, EntityDef entity, long id) =>
        Read(connection, null, entity, id) is { } record ? Calculated(entity, record) : null;

    /// <summary>The live record <paramref name="id"/> as stored, read in <paramref name="tx"/> when given: computed
    /// fields that are not stored are null (nothing is calculated); references are <see cref="RefValue"/>s.</summary>
    internal Record? Read(DbConnection connection, DbTransaction? tx, EntityDef entity, long id)
    {
        var compiled = dialect.QueryCompiler.Compile(QueryResolver.ById(model, entity, id));
        var row = Query(connection, compiled.Data, tx).FirstOrDefault();
        return row is null ? null : ToRecord(entity, compiled, row);
    }

    /// <summary>D9: <paramref name="record"/> with its computed fields that are not stored calculated.</summary>
    private Record Calculated(EntityDef entity, Record record)
    {
        _calculations.FillNotStored(entity, record);
        return record;
    }

    /// <summary>
    /// D8 step 2, create: the validated values plus defaults (<paramref name="validation"/> after the create defaults),
    /// id null, every reference resolved to a <see cref="RefValue"/> with its display text (read in <paramref name="tx"/>).
    /// </summary>
    internal Dictionary<string, object?> ProposedForCreate(DbConnection connection, DbTransaction tx, EntityDef entity, ValidationResult validation)
    {
        var proposed = new Dictionary<string, object?>(StringComparer.Ordinal) { [entity.Id.Name] = null };
        foreach (var (name, value) in validation.Values) proposed[name] = value;
        return WithReferences(connection, tx, entity, proposed);
    }

    /// <summary>
    /// D8 step 2, update: the stored record read in <paramref name="tx"/> (so the state fields and the other read-only
    /// fields keep their stored values) overlaid with the validated values, references resolved. Stored computed
    /// values in it are the old ones; calculations ignore them.
    /// </summary>
    internal Dictionary<string, object?> ProposedForUpdate(DbConnection connection, DbTransaction tx, EntityDef entity, long id, ValidationResult validation) =>
        Proposed(connection, tx, entity, id, validation.Values);

    /// <summary>
    /// D8 step 2, command: the stored record read in <paramref name="tx"/> overlaid with <paramref name="values"/> (the
    /// <c>sets</c> values and the transition target), references resolved.
    /// </summary>
    internal Dictionary<string, object?> ProposedForCommand(DbConnection connection, DbTransaction tx, EntityDef entity, long id, IReadOnlyDictionary<string, object?> values) =>
        Proposed(connection, tx, entity, id, values);

    private Dictionary<string, object?> Proposed(DbConnection connection, DbTransaction tx, EntityDef entity, long id, IReadOnlyDictionary<string, object?> values)
    {
        var current = Read(connection, tx, entity, id)
            ?? throw new InvalidOperationException($"{entity.Name} {id} is not live inside its own save transaction.");
        var proposed = new Dictionary<string, object?>(current, StringComparer.Ordinal);
        foreach (var (name, value) in values) proposed[name] = value;
        return WithReferences(connection, tx, entity, proposed);
    }

    /// <summary>Each reference given as an id becomes a <see cref="RefValue"/> with the target's display text.</summary>
    private Dictionary<string, object?> WithReferences(DbConnection connection, DbTransaction tx, EntityDef entity, Dictionary<string, object?> values)
    {
        foreach (var field in entity.Fields.Where(f => f.Type == FieldType.Ref))
            if (values.TryGetValue(field.Name, out var value) && value is long refId)
                values[field.Name] = new RefValue(refId, Display(connection, tx, Target(field), refId));
        return values;
    }

    /// <summary>
    /// D8 step 4: runs <paramref name="rules"/> (in order) on <paramref name="proposed"/> with every computed field
    /// calculated (<paramref name="calculated"/> for the stored ones, the others now) and returns their <c>rule</c> errors
    /// in rule order. No invoker call when <paramref name="rules"/> is empty.
    /// </summary>
    internal List<FieldError> CheckRules(EntityDef entity, IReadOnlyList<string> rules,
        IReadOnlyDictionary<string, object?> proposed, IReadOnlyDictionary<string, object?> calculated) =>
        rules.Count == 0 ? [] : _rules.Check(rules, _calculations.ForRules(entity, proposed, calculated));

    /// <summary>D8 step 5: the calculated stored values join the write values, in storage form.</summary>
    internal void AddStored(EntityDef entity, Dictionary<string, object?> write, IReadOnlyDictionary<string, object?> calculated)
    {
        foreach (var (name, value) in calculated) write[name] = dialect.Values.ToDb(entity.Field(name)!, value);
    }

    private (List<IDictionary<string, object?>> Rows, int Total, CompiledQuery Compiled) Run(ResolvedQuery query)
    {
        var compiled = dialect.QueryCompiler.Compile(query);
        using var connection = dialect.Connections.Open();
        var rows = Query(connection, compiled.Data, null);
        var total = Convert.ToInt32(connection.ExecuteScalar(compiled.Count.Sql, Params(compiled.Count)), CultureInfo.InvariantCulture);
        return (rows, total, compiled);
    }

    private static List<FieldError> Errors(QueryResolution resolution) =>
        resolution.Errors.Select(e => new FieldError(e.Parameter, e.Code, e.Message)).ToList();

    private static List<IDictionary<string, object?>> Query(DbConnection connection, CompiledSql sql, DbTransaction? tx) =>
        connection.Query(sql.Sql, Params(sql), tx)
            .Cast<IDictionary<string, object>>()
            .Select(r => (IDictionary<string, object?>)r.ToDictionary(kv => kv.Key, kv => (object?)kv.Value))
            .ToList();

    private Record ToRecord(EntityDef entity, CompiledQuery compiled, IDictionary<string, object?> row)
    {
        var values = Typed(compiled, row);
        var record = new Record();
        foreach (var f in entity.Fields)
            record[f.Name] = values.TryGetValue(f.Name, out var v) ? v.Value : null;
        return record;
    }

    private QueryRow ToQueryRow(CompiledQuery compiled, IDictionary<string, object?> row)
    {
        var result = new QueryRow();
        foreach (var (path, (field, value)) in Typed(compiled, row)) result.Set(path, field, value);
        return result;
    }

    /// <summary>
    /// Typed values keyed by path in select order. A reference becomes a <see cref="RefValue"/> whose display is the
    /// column with <see cref="ResolvedField.DisplayOf"/> equal to its path, or its id as text when there is none
    /// (the target displays its id) or that value is null; an unset reference is null.
    /// </summary>
    private Dictionary<string, (FieldDef Field, object? Value)> Typed(CompiledQuery compiled, IDictionary<string, object?> row)
    {
        var cells = compiled.Values(row).ToList();
        var displays = cells.Where(c => c.Field.DisplayOf is not null)
            .ToDictionary(c => c.Field.DisplayOf!, c => Text(dialect.Values.FromDb(c.Field.Field, c.Stored)), StringComparer.Ordinal);
        var result = new Dictionary<string, (FieldDef, object?)>(StringComparer.Ordinal);
        foreach (var (field, stored) in cells.Where(c => c.Field.DisplayOf is null))
        {
            var value = dialect.Values.FromDb(field.Field, stored);
            if (field.Field.Type == FieldType.Ref && value is long id)
                value = new RefValue(id, displays.TryGetValue(field.Path, out var d) && d is not null ? d : Text(id)!);
            result[field.Path] = (field.Field, value);
        }
        return result;
    }

    private static string? Text(object? value) => value is null ? null : Convert.ToString(value, CultureInfo.InvariantCulture);

    private static DynamicParameters Params(CompiledSql sql) => new(sql.Parameters);
}
