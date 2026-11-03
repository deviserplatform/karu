namespace Karu.Extensions.Sdk;

/// <summary>
/// The outcome of a command handler (immutable): valid with zero or more changes to fields of its own record, or invalid
/// with one or more errors on such fields or on no field. A failed result has no changes.
/// <para>Change values are string, int, decimal, bool, <see cref="DateOnly"/>, <see cref="DateTime"/> (UTC), a
/// reference as <see cref="long"/> or <see cref="RecordRef"/> (its id is used), an enum as string, or null. The invoker
/// checks each change against the record's schema.</para>
/// </summary>
public sealed class HandlerResult
{
    HandlerResult(IReadOnlyList<KeyValuePair<string, object?>> changes, IReadOnlyList<RuleError> errors)
    {
        Changes = changes;
        Errors = errors;
    }

    /// <summary>Valid, with no changes.</summary>
    public static HandlerResult Ok { get; } = new([], []);

    /// <summary>A new valid result with <paramref name="field"/> set to <paramref name="value"/>. Setting a field again
    /// replaces its value and keeps its first position. Throws <see cref="InvalidOperationException"/> on a failed
    /// result.</summary>
    public HandlerResult Set(string field, object? value)
    {
        ArgumentException.ThrowIfNullOrEmpty(field);
        if (!Valid) throw new InvalidOperationException("A failed handler result has no changes.");
        var changes = Changes.ToList();
        var i = changes.FindIndex(c => c.Key == field);
        if (i >= 0) changes[i] = new(field, value);
        else changes.Add(new(field, value));
        return new(changes.AsReadOnly(), []);
    }

    /// <summary>Invalid, with one error on <paramref name="field"/>, or on the whole record when it is null.</summary>
    public static HandlerResult Fail(string? field, string message) => new([], [new RuleError(field, message)]);

    /// <summary>Invalid, with these errors (at least one), in this order.</summary>
    public static HandlerResult Fail(params RuleError[] errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        if (errors.Length == 0) throw new ArgumentException("A failed handler result needs at least one error.", nameof(errors));
        if (errors.Any(e => e is null)) throw new ArgumentNullException(nameof(errors));
        return new([], errors.ToArray());
    }

    /// <summary>True when there are no errors.</summary>
    public bool Valid => Errors.Count == 0;

    /// <summary>The changes in the order of their first <see cref="Set"/>; empty on a failed result.</summary>
    public IReadOnlyList<KeyValuePair<string, object?>> Changes { get; }

    /// <summary>The errors in order; empty on a valid result.</summary>
    public IReadOnlyList<RuleError> Errors { get; }
}
