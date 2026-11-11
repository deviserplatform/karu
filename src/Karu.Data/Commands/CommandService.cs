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
        if (command.Kind != CommandKind.Custom)
            throw new ArgumentException($"Command {command.Name} is a kind: {command.Kind.ToString().ToLowerInvariant()} command; it runs as the standard action", nameof(command));
        var entity = model.FindEntity(command.Entity)
            ?? throw new ArgumentException($"Command {command.Name} runs on {command.Entity}, which the model does not hold", nameof(command));

        return RootSave.Execute(dialect, _pipeline, approvals, caller,
            scope => _records.Hidden(scope, entity, id)
                ? WriteOutcome.Failed(WriteStatus.NotFound, [new FieldError(null, "notFound", $"{entity.Label.Text} {id.ToString(System.Globalization.CultureInfo.InvariantCulture)} was not found.")])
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
}
