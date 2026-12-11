namespace Karu.Metamodel;

/// <summary>The type of a record key part. The runtime maps it to the SDK's <c>RecordKeyPartType</c>; the metamodel
/// references no other project.</summary>
public enum KeyType { Int, Uuid, String }

/// <summary>Where an entity's key comes from: <see cref="Surrogate"/> is the platform <c>id</c> of an entity that
/// declares none; <see cref="Declared"/> is an <c>id:</c> of the application model or the id of a mapped table.</summary>
public enum KeySource { Surrogate, Declared }

/// <summary>An entity's key (add-record-keys design D4). In this change it always has one part, the <c>id</c> field.</summary>
/// <param name="Parts">The key fields in order.</param>
/// <param name="Source">Whether the key is the platform surrogate or declared.</param>
/// <param name="Type">The key's type.</param>
/// <param name="Assigned">True when the application, not the database, gives the key on create.</param>
/// <param name="Generation">How the database fills a generated key; <see cref="KeyGeneration.None"/> for an assigned key.</param>
/// <param name="MaxLength">A string key's maximum length; null for other keys.</param>
public sealed record KeyDef(IReadOnlyList<FieldDef> Parts, KeySource Source, KeyType Type, bool Assigned,
    KeyGeneration Generation, int? MaxLength)
{
    /// <summary>The key of an entity without <c>id:</c>: an integer the database generates (identity), not assigned.</summary>
    public static KeyDef Surrogate(FieldDef id) =>
        new([id], KeySource.Surrogate, KeyType.Int, false, KeyGeneration.Identity, null);

    /// <summary>The key's only part.</summary>
    /// <exception cref="InvalidOperationException">The key has more than one part.</exception>
    public FieldDef Single => Parts.Count == 1 ? Parts[0]
        : throw new InvalidOperationException($"The key has {Parts.Count} parts; it is not a single key.");
}
