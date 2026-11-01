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
}

/// <summary>
/// Outcome of <see cref="RecordService.Delete"/>: the status, and for <see cref="DeleteStatus.NotAvailable"/> one
/// <c>notAvailable</c> error, for <see cref="DeleteStatus.Referenced"/> one <c>referenced</c> error per referencing
/// entity in model order. Every error has a null field. Empty for Deleted and Missing.
/// </summary>
public sealed record DeleteResult(DeleteStatus Status, IReadOnlyList<FieldError> Errors)
{
    public bool IsDeleted => Status == DeleteStatus.Deleted;

    internal static DeleteResult Deleted { get; } = new(DeleteStatus.Deleted, []);
    internal static DeleteResult Missing { get; } = new(DeleteStatus.Missing, []);
}
