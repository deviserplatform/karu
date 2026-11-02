namespace Karu.Extensions.Sdk;

/// <summary>One rule error: a message on a field of the input entity, or on the whole record when
/// <see cref="Field"/> is null.</summary>
public sealed record RuleError
{
    public RuleError(string? Field, string Message)
    {
        if (string.IsNullOrEmpty(Message)) throw new ArgumentException("A rule error needs a message.", nameof(Message));
        if (Field is "") throw new ArgumentException("A rule error's field is a field name or null.", nameof(Field));
        this.Field = Field;
        this.Message = Message;
    }

    public string? Field { get; }
    public string Message { get; }
}

/// <summary>The outcome of a rule: valid with no errors, or invalid with one or more errors.</summary>
public sealed class RuleResult
{
    RuleResult(IReadOnlyList<RuleError> errors) => Errors = errors;

    /// <summary>The rule passed.</summary>
    public static RuleResult Ok { get; } = new([]);

    /// <summary>The rule failed with one error on <paramref name="field"/>, or on the whole record when it is null.</summary>
    public static RuleResult Fail(string? field, string message) => new([new RuleError(field, message)]);

    /// <summary>The rule failed with these errors (at least one), in this order.</summary>
    public static RuleResult Fail(params RuleError[] errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        if (errors.Length == 0) throw new ArgumentException("A failed rule result needs at least one error.", nameof(errors));
        if (errors.Any(e => e is null)) throw new ArgumentNullException(nameof(errors));
        return new(errors.ToArray());
    }

    public bool Valid => Errors.Count == 0;

    public IReadOnlyList<RuleError> Errors { get; }
}
