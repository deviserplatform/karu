using Karu.Extensions.Sdk;

namespace Karu.Extensions.Testing;

/// <summary>The outcome of <see cref="ExtensionTestHost.Handle"/> (add-handlers-and-events design D9): valid exactly when
/// there are no errors. <see cref="Changes"/> holds the handler's changes in order with typed values (string, int,
/// decimal, bool, <see cref="DateOnly"/>, <see cref="DateTime"/>, an enum as string, a reference as its <see cref="long"/>
/// id, or null), read back from the invocation's JSON; empty when invalid. <see cref="Errors"/> holds the errors in the
/// handler's order. <see cref="CollectionChanges"/> holds the collections the handler replaced with
/// <see cref="HandlerResult.SetChildren"/>, each item with typed values as for <see cref="Changes"/> (plus <c>id</c> as a
/// <see cref="long"/> for an updated child).</summary>
public sealed record HandlerOutcome(
    bool Valid, IReadOnlyList<KeyValuePair<string, object?>> Changes, IReadOnlyList<RuleError> Errors)
{
    public IReadOnlyList<KeyValuePair<string, IReadOnlyList<IReadOnlyDictionary<string, object?>>>> CollectionChanges { get; init; } = [];

    /// <summary>The items the handler gave <paramref name="collection"/>, or null when it did not replace it.</summary>
    public IReadOnlyList<IReadOnlyDictionary<string, object?>>? Children(string collection) =>
        CollectionChanges.FirstOrDefault(c => c.Key == collection).Value;
}
