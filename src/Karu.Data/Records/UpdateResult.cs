namespace Karu.Data.Records;

/// <summary>
/// Outcome of an update call (design D6): the stored record; or the field errors, nothing written; or
/// <see cref="NotFound"/> when no live record has the id, nothing written.
/// </summary>
public sealed record UpdateResult(Record? Record, IReadOnlyList<FieldError> Errors, bool NotFound)
{
    public bool IsValid => !NotFound && Errors.Count == 0;

    internal static UpdateResult Missing { get; } = new(null, [], true);
}
