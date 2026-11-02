using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Data.Commands;

/// <summary>
/// Runs a custom command (transition and/or sets) on one live record (design D7). The caller's role is checked by the
/// endpoint before <see cref="Run"/> (design D4); this service does not call <see cref="Access"/>.
/// </summary>
/// <param name="time">The clock of <c>$now</c>; <see cref="TimeProvider.System"/> when null.</param>
/// <param name="extensions">The invoker of calculations and rules (add-extension-sdk D8): the stored computed fields are
/// recalculated from the record as the command would store it, in the command's transaction, and written by the guarded
/// update. An entity with computed fields and no invoker throws <see cref="InvalidOperationException"/>; a failing
/// calculation throws <see cref="ExtensionFailedException"/> and nothing is written. The entity's rules, then the
/// command's, run on the record as it would be stored; their errors return <see cref="CommandStatus.Invalid"/>.</param>
public sealed class CommandService(IDialectProvider dialect, AppModel model, TimeProvider? time = null, IExtensionInvoker? extensions = null)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly RecordService _records = new(dialect, model, extensions);

    /// <summary>Test seam: runs on the command's connection and transaction right before the guarded write, so a test
    /// can change the state in the meantime (a concurrent change on PostgreSQL, the same transaction on SQLite).</summary>
    internal Action<DbConnection, DbTransaction>? BeforeWrite { get; init; }

    /// <summary>
    /// In one transaction: (1) the record must be live; (2) <paramref name="input"/> is validated against the command's
    /// input fields (an undefined element counts as <c>{}</c>; reference inputs must name live records); (3) the
    /// availability condition <c>All(state in from, availableWhen)</c> must match the record; (4) the <c>sets</c> values
    /// and the transition target are built and checked against the target fields' rules; (5) the update is guarded by
    /// the state field's <c>from</c> values; (6) commit and read back.
    /// </summary>
    /// <exception cref="ArgumentException">The command is a <c>kind</c> command, or its entity is not in the model.</exception>
    public CommandResult Run(CommandDef command, long id, JsonElement input, Caller caller)
    {
        if (command.Kind != CommandKind.Custom)
            throw new ArgumentException($"Command {command.Name} is a kind: {command.Kind.ToString().ToLowerInvariant()} command; it runs as the standard action", nameof(command));
        var entity = model.FindEntity(command.Entity)
            ?? throw new ArgumentException($"Command {command.Name} runs on {command.Entity}, which the model does not hold", nameof(command));
        var body = input.ValueKind == JsonValueKind.Undefined ? EmptyObject() : input;
        var rules = RecordRules.ForCommand(entity, command);
        _records.Calculations.Require(entity, rules);

        using var connection = dialect.Connections.Open();
        using var tx = connection.BeginTransaction();

        // 1. Live.
        if (!Exists(connection, tx, entity, id))
            return Fail(tx, CommandStatus.NotFound, NotFound(entity, id));

        // 2. Input.
        var validation = FieldRules.ValidateFields(command.Input, body, command.Label.Text);
        var errors = validation.Errors.ToList();
        foreach (var field in command.Input.Where(f => f.Type == FieldType.Ref))
        {
            if (!validation.Values.TryGetValue(field.Name, out var value) || value is not long refId) continue;
            var target = model.FindEntity(field.Target!.QualifiedName)
                ?? throw new InvalidOperationException($"Unknown entity '{field.Target.QualifiedName}'.");
            if (!Exists(connection, tx, target, refId))
                errors.Add(new FieldError(field.Name, "reference", $"{target.Label.Text} {Text(refId)} does not exist."));
        }
        if (errors.Count > 0)
            return Fail(tx, CommandStatus.Invalid, InFieldOrder(command.Input, errors));

        // 3. Availability.
        if (ActionConditions.Command(command) is { } condition && !Matches(connection, tx, entity, id, condition))
            return Fail(tx, CommandStatus.NotAvailable, [NotAvailable(connection, tx, command, entity, id)]);

        // 4. Values: sets, checked against the target fields, then the transition target.
        var (values, setErrors) = SetValues(command, entity, validation, caller);
        if (setErrors.Count > 0)
            return Fail(tx, CommandStatus.Invalid, setErrors);
        if (command.Transition is { } t) values[t.Field] = t.To;

        // 5. Guarded write.
        var stored = values.ToDictionary(kv => kv.Key, kv => dialect.Values.ToDb(entity.Field(kv.Key)!, kv.Value));
        if (RecordCalculations.HasStored(entity) || rules.Count > 0)
        {
            // add-extension-sdk D8 steps 2, 3 and 5: the stored record plus sets and the transition target, read in the
            // transaction; its stored calculations join the guarded update.
            var proposed = _records.ProposedForCommand(connection, tx, entity, id, values);
            var calculated = _records.Calculations.Stored(entity, proposed);
            _records.AddStored(entity, stored, calculated);

            // D8 step 4: the entity's rules, then the command's; errors in rule order, answered like an invalid input.
            var ruleErrors = _records.CheckRules(entity, rules, proposed, calculated);
            if (ruleErrors.Count > 0)
                return Fail(tx, CommandStatus.Invalid, ruleErrors);
        }
        UpdateGuard? guard = null;
        if (command.Transition is { } tr)
        {
            var stateField = entity.Field(tr.Field)!;
            guard = new UpdateGuard(tr.Field, tr.From.Select(v => dialect.Values.ToDb(stateField, v)).ToList());
        }
        var update = dialect.Writes.Update(entity, id, stored, guard);
        BeforeWrite?.Invoke(connection, tx);
        try
        {
            if (connection.Execute(update.Sql, new DynamicParameters(update.Parameters), tx) == 0)
            {
                // A concurrent change: the record is gone, or (guarded) its state left the from states.
                if (!Exists(connection, tx, entity, id))
                    return Fail(tx, CommandStatus.NotFound, NotFound(entity, id));
                return Fail(tx, CommandStatus.NotAvailable, [NotAvailable(connection, tx, command, entity, id)]);
            }
            tx.Commit();
        }
        catch (DbException ex) when (dialect.Errors.TryMapUnique(ex, entity) is { } fieldName)
        {
            tx.Rollback();
            var label = entity.Field(fieldName)?.Label.Text ?? fieldName;
            return CommandResult.Failed(CommandStatus.Invalid, [new FieldError(fieldName, "unique", $"{label} is already used.")]);
        }

        // 6. Read back.
        var record = _records.Get(entity, id)
            ?? throw new InvalidOperationException($"{entity.Name} {id} could not be read back after {command.Name}.");
        return CommandResult.Ok(record);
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
            json[target.Name] = ToNode(value);
        }

        // Re-check with the target fields' rules; the input rules and the load-time type checks do not cover them all.
        var check = FieldRules.ValidateFields(targets, JsonSerializer.SerializeToElement(json), entity.Label.Text);
        if (!check.IsValid) return (new Dictionary<string, object?>(), InFieldOrder(entity.Fields, check.Errors.ToList()));
        return (new Dictionary<string, object?>(check.Values, StringComparer.Ordinal), []);
    }

    /// <summary>A typed value as the JSON that <see cref="FieldRules"/> accepts for the same type.</summary>
    private static JsonNode? ToNode(object? value) => value switch
    {
        null => null,
        string s => JsonValue.Create(s),
        bool b => JsonValue.Create(b),
        int i => JsonValue.Create(i),
        long l => JsonValue.Create(l),
        decimal d => JsonValue.Create(d.ToString(Inv)),
        DateOnly d => JsonValue.Create(d.ToString(StorageValues.DateFormat, Inv)),
        DateTime dt => JsonValue.Create(dt.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", Inv)),
        _ => throw new NotSupportedException(value.GetType().Name),
    };

    private bool Exists(DbConnection connection, DbTransaction tx, EntityDef entity, long id)
    {
        var count = dialect.QueryCompiler.Compile(QueryResolver.Exists(entity, id)).Count;
        return Convert.ToInt64(connection.ExecuteScalar(count.Sql, new DynamicParameters(count.Parameters), tx), Inv) > 0;
    }

    private bool Matches(DbConnection connection, DbTransaction tx, EntityDef entity, long id, ConditionDef condition)
    {
        var count = dialect.QueryCompiler.Compile(QueryResolver.Matching(model, entity, [id], condition, dialect.Values)).Count;
        return Convert.ToInt64(connection.ExecuteScalar(count.Sql, new DynamicParameters(count.Parameters), tx), Inv) > 0;
    }

    /// <summary><c>"&lt;Command label&gt; is not available for &lt;Entity label&gt; &lt;id&gt; in state &lt;current&gt;."</c>,
    /// the state read in the same transaction. The state field is the transition's, else the entity's first state
    /// machine's; without one the message ends after the id.</summary>
    private FieldError NotAvailable(DbConnection connection, DbTransaction tx, CommandDef command, EntityDef entity, long id)
    {
        var stateField = command.Transition?.Field ?? entity.StateMachines.FirstOrDefault()?.Field;
        var message = $"{command.Label.Text} is not available for {entity.Label.Text} {Text(id)}";
        if (stateField is not null && CurrentValue(connection, tx, entity, id, stateField) is { } state)
            message += $" in state {state}";
        return new FieldError(null, "notAvailable", message + ".");
    }

    private string? CurrentValue(DbConnection connection, DbTransaction tx, EntityDef entity, long id, string field)
    {
        var compiled = dialect.QueryCompiler.Compile(QueryResolver.ById(model, entity, id));
        var row = connection.Query(compiled.Data.Sql, new DynamicParameters(compiled.Data.Parameters), tx)
            .Cast<IDictionary<string, object>>()
            .Select(r => (IDictionary<string, object?>)r.ToDictionary(kv => kv.Key, kv => (object?)kv.Value))
            .FirstOrDefault();
        if (row is null) return null;
        foreach (var (resolved, stored) in compiled.Values(row))
            if (resolved.DisplayOf is null && resolved.Path == field)
                return Text(dialect.Values.FromDb(resolved.Field, stored));
        return null;
    }

    private static CommandResult Fail(DbTransaction tx, CommandStatus status, IReadOnlyList<FieldError> errors)
    {
        tx.Rollback();
        return CommandResult.Failed(status, errors);
    }

    private static List<FieldError> NotFound(EntityDef entity, long id) =>
        [new FieldError(null, "notFound", $"{entity.Label.Text} {Text(id)} was not found.")];

    /// <summary>Errors sorted by field order (stable); errors on no field or an unknown key go last.</summary>
    private static List<FieldError> InFieldOrder(IReadOnlyList<FieldDef> fields, List<FieldError> errors)
    {
        var rank = fields.Select((f, i) => (f.Name, i)).ToDictionary(x => x.Name, x => x.i, StringComparer.Ordinal);
        return errors.Select((e, i) => (e, i))
            .OrderBy(x => x.e.Field is { } f && rank.TryGetValue(f, out var r) ? r : int.MaxValue)
            .ThenBy(x => x.i)
            .Select(x => x.e).ToList();
    }

    private static JsonElement EmptyObject() => JsonDocument.Parse("{}").RootElement;

    private static string? Text(object? value) => value is null ? null : Convert.ToString(value, Inv);
}
