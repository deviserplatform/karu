using System.Text.Json.Nodes;

namespace Karu.Extensions.Testing;

/// <summary>The outcome of <see cref="ExtensionTestHost.Filter"/>: the condition in the explicit form (for example
/// <c>{"field":"status","op":"ne","value":"Draft"}</c>), or null when the filter does not restrict.</summary>
public sealed record RowFilterOutcome(JsonNode? Condition)
{
    /// <summary>True when the filter returned no condition: the caller sees every live record.</summary>
    public bool IsUnrestricted => Condition is null;
}
