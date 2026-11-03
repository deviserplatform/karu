using Karu.Extensions.Sdk;

namespace Karu.Extensions.Testing;

/// <summary>The outcome of <see cref="ExtensionTestHost.Handle"/> (add-handlers-and-events design D9): valid exactly when
/// there are no errors. <see cref="Changes"/> holds the handler's changes in order with typed values (string, int,
/// decimal, bool, <see cref="DateOnly"/>, <see cref="DateTime"/>, an enum as string, a reference as its <see cref="long"/>
/// id, or null), read back from the invocation's JSON; empty when invalid. <see cref="Errors"/> holds the errors in the
/// handler's order.</summary>
public sealed record HandlerOutcome(
    bool Valid, IReadOnlyList<KeyValuePair<string, object?>> Changes, IReadOnlyList<RuleError> Errors);
