using System.Data.Common;
using System.Text.Json;
using Karu.Data.Dialect;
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
public sealed class CommandService(IDialectProvider dialect, AppModel model, TimeProvider? time = null, IExtensionInvoker? extensions = null, Karu.Data.Approvals.ApprovalRuntimeContext? approvals = null)
{
    private readonly SavePipeline _pipeline = new(dialect, model, extensions, time);
    private readonly RecordService _records = new(dialect, model, extensions);

    internal Action<DbConnection>? BeforeGate { get; init; }
    internal Action<DbConnection, DbTransaction>? AfterGate { get; init; }

    /// <summary>Test seam: runs on the command's connection and transaction right before the guarded write, so a test
    /// can change the state in the meantime (a concurrent change on PostgreSQL, the same transaction on SQLite).</summary>
    internal Action<DbConnection, DbTransaction>? BeforeWrite
    {
        get => _pipeline.BeforeWrite;
        init => _pipeline.BeforeWrite = value;
    }

    /// <summary>
    /// In one transaction: (0) a record that the caller's row filter hides is NotFound, as a missing one, before the core
    /// and so before anything is written; (1) the record must be live; (2) <paramref name="input"/> is validated against the command's
    /// input fields (an undefined element counts as <c>{}</c>; reference inputs must name live records); (3) the
    /// availability condition <c>All(state in from, availableWhen)</c> must match the record; (4) the <c>sets</c> values
    /// and the transition target are built and checked against the target fields' rules; (5) the update is guarded by
    /// the state field's <c>from</c> values; (6) commit and read back.
    /// </summary>
    /// <exception cref="ArgumentException">The command is a <c>kind</c> command, or its entity is not in the model.</exception>
    public CommandResult Run(CommandDef command, long id, JsonElement input, Caller caller)
    {
        // An integer key is positive: any other number names no record (a RecordKey cannot hold it).
        if (id <= 0) return NotFound(command, id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return Run(command, RecordKey.Of(id), input, caller);
    }

    /// <summary>As <see cref="Run(CommandDef, long, JsonElement, Caller)"/>, for an int id (an overload of its own, so that an int
    /// argument is not ambiguous between the <see cref="long"/> and <see cref="RecordKey"/> overloads).</summary>
    public CommandResult Run(CommandDef command, int id, JsonElement input, Caller caller) => Run(command, (long)id, input, caller);

    /// <summary>
    /// As <see cref="Run(CommandDef, long, JsonElement, Caller)"/>, on the record with this key of any type. A key from the wire is
    /// typed by guessing, so it is parsed again as the entity's key type; a key that does not parse is a record that does not
    /// exist (<see cref="CommandStatus.NotFound"/>, nothing is opened or written).
    /// </summary>
    public CommandResult Run(CommandDef command, RecordKey key, JsonElement input, Caller caller)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (command.Kind != CommandKind.Custom)
            throw new ArgumentException($"Command {command.Name} is a kind: {command.Kind.ToString().ToLowerInvariant()} command; it runs as the standard action", nameof(command));
        var entity = model.FindEntity(command.Entity)
            ?? throw new ArgumentException($"Command {command.Name} runs on {command.Entity}, which the model does not hold", nameof(command));

        if (SavePipeline.NormalizeKey(entity, key) is not { } id) return NotFound(command, key.Text);

        return RootSave.Execute(dialect, _pipeline, approvals, caller,
            scope => _records.Hidden(scope, entity, id)
                ? WriteOutcome.Failed(WriteStatus.NotFound, [new FieldError(null, "notFound", $"{entity.Label.Text} {id.Text} was not found.")])
                : _pipeline.Run(scope, command, id, input), (_, outcome) =>
            {
                if (!outcome.IsOk) return CommandResult.Failed(outcome.Status switch
                {
                    WriteStatus.NotFound => CommandStatus.NotFound,
                    WriteStatus.NotAvailable => CommandStatus.NotAvailable,
                    WriteStatus.Invalid => CommandStatus.Invalid,
                    _ => throw new InvalidOperationException($"A command ended as {outcome.Status}."),
                }, outcome.Errors);
                var record = _records.Get(entity, id)
                    ?? throw new InvalidOperationException($"{entity.Name} {id} could not be read back after {command.Name}.");
                return CommandResult.Ok(record);
            }, BeforeGate, AfterGate);
    }

    /// <summary>
    /// Runs a platform-only command for the scheduled job <paramref name="job"/> (scheduled-jobs D8): the same transaction,
    /// row filter, availability, input, rules, calculations, handlers, audit, events and notifications as <see cref="Run"/>,
    /// with the caller <see cref="Karu.Data.Jobs.PlatformJobContext.JobCaller"/> and a job scope (actor <c>System</c>, no user).
    /// A record the row filter hides from System is <c>notFound</c>. A write that would start an approval is rolled back
    /// whole and answers <c>approvalUnavailable</c> (a run started by System has no requester).
    /// </summary>
    /// <exception cref="InvalidOperationException">The command is not a custom command listed for System only.</exception>
    internal JobCommandResult RunForJob(CommandDef command, long id, JsonElement input, string job)
    {
        if (id <= 0) return JobNotFound(command, id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return RunForJob(command, RecordKey.Of(id), input, job);
    }

    internal JobCommandResult RunForJob(CommandDef command, int id, JsonElement input, string job) => RunForJob(command, (long)id, input, job);

    /// <summary>As <see cref="RunForJob(CommandDef, long, JsonElement, string)"/>, on the record with this key of any type (parsed
    /// again as the entity's key type; a key that does not parse is <c>notFound</c>).</summary>
    internal JobCommandResult RunForJob(CommandDef command, RecordKey key, JsonElement input, string job)
    {
        ArgumentNullException.ThrowIfNull(key);
        // The builder turns a [System] permission into SystemOnly with no roles; a code-built command may list System instead.
        if (command.Kind != CommandKind.Custom || !(command.SystemOnly || (command.Roles.Count == 1 && command.Roles[0] == "System")))
            throw new InvalidOperationException($"Command {command.Name} is not a custom command with exactly [System] permission; a job runs those only.");
        var entity = model.FindEntity(command.Entity)
            ?? throw new InvalidOperationException($"Command {command.Name} runs on {command.Entity}, which the model does not hold.");
        if (SavePipeline.NormalizeKey(entity, key) is not { } id) return JobNotFound(command, key.Text);
        try
        {
            return RootSave.Execute(dialect, _pipeline, approvals, Karu.Data.Jobs.PlatformJobContext.JobCaller,
                scope => _records.Hidden(scope, entity, id)
                    ? WriteOutcome.Failed(WriteStatus.NotFound, [new FieldError(null, "notFound", $"{entity.Label.Text} {id.Text} was not found.")])
                    : _pipeline.Run(scope.AsJob(job), command, id, input), (_, outcome) =>
                {
                    if (outcome.IsOk) return JobCommandResult.Success();
                    var status = outcome.Status switch
                    {
                        WriteStatus.NotFound => JobCommandStatus.NotFound,
                        WriteStatus.NotAvailable => JobCommandStatus.NotAvailable,
                        WriteStatus.Invalid => JobCommandStatus.Invalid,
                        _ => throw new InvalidOperationException($"A command ended as {outcome.Status}."),
                    };
                    return new JobCommandResult(status, [.. outcome.Errors.Select(e => new JobFieldError(e.Field, e.Code, e.Message))]);
                }, BeforeGate, AfterGate);
        }
        catch (Karu.Data.Approvals.ApprovalUnavailableException unavailable)
        {
            // The root transaction was rolled back when the exception unwound RootSave: nothing of the command is written.
            return new JobCommandResult(JobCommandStatus.ApprovalUnavailable,
                [new JobFieldError(null, JobCommandStatus.ApprovalUnavailable, unavailable.Message)]);
        }
    }

    private CommandResult NotFound(CommandDef command, string key) =>
        CommandResult.Failed(CommandStatus.NotFound, [new FieldError(null, "notFound", NotFoundText(command, key))]);

    private JobCommandResult JobNotFound(CommandDef command, string key) =>
        new(JobCommandStatus.NotFound, [new JobFieldError(null, "notFound", NotFoundText(command, key))]);

    private string NotFoundText(CommandDef command, string key) =>
        $"{(model.FindEntity(command.Entity)?.Label.Text ?? command.Entity)} {key} was not found.";
}
