namespace Karu.Metamodel;

/// <summary>What a collection command does to one item of its collection (add-collection-commands D1).</summary>
public enum CollectionAction { Add, Change, Remove }

/// <summary>
/// The <c>collection</c> block of a custom command: <c>collection: { name: lines, action: add, merge: { quantity: sum } }</c>.
/// The command's input is derived from the child entity (design D4): the key, then <see cref="Fields"/>, then
/// <see cref="NewKeyInput"/> on change.
/// </summary>
public sealed record CollectionActionDef
{
    /// <param name="collection">The root's collection name, e.g. lines.</param>
    /// <param name="key">The collection's key field, e.g. product.</param>
    /// <param name="fields">The child fields other than the key that the command takes, in child declaration order;
    /// empty for remove.</param>
    /// <param name="merge">The number fields summed into an existing item with the same key; empty when none.</param>
    /// <exception cref="ArgumentException">Remove with fields or merge, a merge field that is not one of the fields, or the
    /// key among the fields.</exception>
    public CollectionActionDef(string collection, CollectionAction action, string key, IReadOnlyList<string> fields, IReadOnlyList<string> merge)
    {
        if (action == CollectionAction.Remove && (fields.Count > 0 || merge.Count > 0))
            throw new ArgumentException($"Collection action on {collection}: remove takes the key only, no fields or merge");
        if (fields.Contains(key))
            throw new ArgumentException($"Collection action on {collection}: the key '{key}' is not one of the other fields", nameof(fields));
        if (merge.FirstOrDefault(m => !fields.Contains(m)) is { } stray)
            throw new ArgumentException($"Collection action on {collection}: the merge field '{stray}' is not one of the fields", nameof(merge));
        Collection = collection;
        Action = action;
        Key = key;
        Fields = fields.ToArray();
        Merge = merge.ToArray();
    }

    public string Collection { get; }
    public CollectionAction Action { get; }
    public string Key { get; }
    public IReadOnlyList<string> Fields { get; }
    public IReadOnlyList<string> Merge { get; }

    /// <summary>The optional input that moves a changed item to another key: <c>new</c> + the key in Pascal case
    /// (<c>newProduct</c>); null unless the action is change.</summary>
    public string? NewKeyInput => Action == CollectionAction.Change ? NewKeyName(Key) : null;

    /// <summary><c>new</c> + <paramref name="key"/> with its first letter upper case, e.g. newProduct.</summary>
    public static string NewKeyName(string key) => "new" + char.ToUpperInvariant(key[0]) + key[1..];
}
