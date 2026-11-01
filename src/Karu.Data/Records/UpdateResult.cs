namespace Karu.Data.Records;

/// <summary>
/// Outcome of an update call (design D6): the stored record; or the field errors, nothing written; or
/// <see cref="NotFound"/> when no live record has the id, nothing written; or <see cref="NotAvailable"/> when the
/// entity's <c>readonlyWhen</c> holds for the record or an explicit <c>kind: update</c> command's <c>availableWhen</c>
/// does not, with one <c>notAvailable</c> error whose field is null, nothing written.
/// </summary>
public sealed record UpdateResult(Record? Record, IReadOnlyList<FieldError> Errors, bool NotFound)
{
    /// <summary>True when the update was refused by <c>readonlyWhen</c> or <c>availableWhen</c> (409 <c>notAvailable</c>).</summary>
    public bool NotAvailable { get; init; }

    public bool IsValid => !NotFound && !NotAvailable && Errors.Count == 0;

    internal static UpdateResult Missing { get; } = new(null, [], true);

    internal static UpdateResult Refused(FieldError error) => new(null, [error], false) { NotAvailable = true };
}
