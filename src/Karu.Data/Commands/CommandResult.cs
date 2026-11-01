using Karu.Data.Records;

namespace Karu.Data.Commands;

/// <summary>How a command run ended (design D7).</summary>
public enum CommandStatus
{
    /// <summary>The command ran; <see cref="CommandResult.Record"/> is the stored record.</summary>
    Ok,

    /// <summary>No live record has the id; nothing written (404 <c>notFound</c>).</summary>
    NotFound,

    /// <summary>The record's state is not a <c>from</c> state, <c>availableWhen</c> is false, or the guarded write
    /// missed because the state changed concurrently; nothing written (409 <c>notAvailable</c>).</summary>
    NotAvailable,

    /// <summary>The input or a value set from it breaks the field rules; nothing written (422).</summary>
    Invalid,
}

/// <summary>
/// Outcome of <see cref="CommandService.Run"/>: <see cref="Record"/> is set only for <see cref="CommandStatus.Ok"/>;
/// <see cref="Errors"/> is empty only for <see cref="CommandStatus.Ok"/>.
/// </summary>
public sealed record CommandResult(CommandStatus Status, Record? Record, IReadOnlyList<FieldError> Errors)
{
    public bool IsOk => Status == CommandStatus.Ok;

    internal static CommandResult Ok(Record record) => new(CommandStatus.Ok, record, []);
    internal static CommandResult Failed(CommandStatus status, IReadOnlyList<FieldError> errors) => new(status, null, errors);
}
