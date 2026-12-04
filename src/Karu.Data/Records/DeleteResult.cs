namespace Karu.Data.Records;

/// <summary>How a delete call ended (design D6).</summary>
public enum DeleteStatus
{
    /// <summary>The record is soft-deleted.</summary>
    Deleted,
    /// <summary>No live record has the id (404); nothing written.</summary>
    Missing,
    /// <summary>An explicit <c>kind: delete</c> command's <c>availableWhen</c> is false for the record (409
    /// <c>notAvailable</c>); nothing written.</summary>
    NotAvailable,
    /// <summary>Live records of other entities, or other records of the same entity, still reference it (409
    /// <c>referenced</c>); nothing written.</summary>
    Referenced,
    /// <summary>The explicit <c>kind: delete</c> command's handler refused (422, code <c>handler</c>, in the handler's
    /// order; add-handlers-and-events D7); nothing written.</summary>
    Invalid,
    /// <summary>The entity is read-only or its deletes are disabled (a mapped entity; the API answers 405 before it
    /// gets here, this guards other callers); nothing written.</summary>
    Disabled,
}

/// <summary>
/// Outcome of <see cref="RecordService.Delete"/>: the status, and for <see cref="DeleteStatus.NotAvailable"/> one
/// <c>notAvailable</c> error, for <see cref="DeleteStatus.Referenced"/> one <c>referenced</c> error per referencing
/// entity in model order (each with a null field), for <see cref="DeleteStatus.Invalid"/> the delete handler's
/// <c>handler</c> errors in its order. Empty for Deleted and Missing.
/// </summary>
public sealed record DeleteResult(DeleteStatus Status, IReadOnlyList<FieldError> Errors)
{
    public bool IsDeleted => Status == DeleteStatus.Deleted;

    internal static DeleteResult Deleted { get; } = new(DeleteStatus.Deleted, []);
    internal static DeleteResult Missing { get; } = new(DeleteStatus.Missing, []);
}
