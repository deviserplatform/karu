using Karu.Extensions.Sdk;

namespace Karu.Data.Records;

/// <summary>How a <see cref="SavePipeline"/> core ended (add-handlers-and-events D7). The public wrappers map it to
/// <see cref="CreateResult"/>, <see cref="UpdateResult"/>, <see cref="DeleteResult"/> and <c>CommandResult</c>.</summary>
internal enum WriteStatus
{
    /// <summary>Written (not committed); <see cref="WriteOutcome.Id"/> is the record key.</summary>
    Ok,
    /// <summary>Field, input, reference, unique or rule errors; nothing written by this core.</summary>
    Invalid,
    /// <summary>No live record has the id (404).</summary>
    NotFound,
    /// <summary>The action or command is not available for the record (409 <c>notAvailable</c>).</summary>
    NotAvailable,
    /// <summary>A delete refused because live records reference the record (409 <c>referenced</c>).</summary>
    Referenced,
    /// <summary>A delete of a read-only entity or one whose deletes are disabled; nothing written.</summary>
    Disabled,
}

/// <summary>
/// The outcome of one write core: <paramref name="Status"/>, the record key (of the entity's key type) for <see cref="WriteStatus.Ok"/> (null
/// otherwise), and the errors (empty for <see cref="WriteStatus.Ok"/> and for a plain
/// <see cref="WriteStatus.NotFound"/> of a standard action).
/// </summary>
internal sealed record WriteOutcome(WriteStatus Status, RecordKey? Id, IReadOnlyList<FieldError> Errors)
{
    public bool IsOk => Status == WriteStatus.Ok;

    public static WriteOutcome Ok(RecordKey id) => new(WriteStatus.Ok, id, []);

    public static WriteOutcome Failed(WriteStatus status, IReadOnlyList<FieldError> errors) => new(status, null, errors);
}
