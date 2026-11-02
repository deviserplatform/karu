using Karu.Extensions.Sdk;

namespace Karu.Extensions.Testing;

/// <summary>The outcome of <see cref="ExtensionTestHost.Check"/>: valid exactly when there are no errors; the errors in
/// the rule's order.</summary>
public sealed record RuleOutcome(bool Valid, IReadOnlyList<RuleError> Errors);
