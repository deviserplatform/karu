namespace Karu.Metamodel;

/// <summary>The type of a record key part. The runtime maps it to the SDK's <c>RecordKeyPartType</c>; the metamodel
/// references no other project.</summary>
public enum KeyType { Int, Uuid, String }

/// <summary>Where an entity's key comes from: <see cref="Surrogate"/> is the platform <c>id</c> of an entity that
/// declares none; <see cref="Declared"/> is an <c>id:</c> of the application model or the id of a mapped table.</summary>
public enum KeySource { Surrogate, Declared }

/// <summary>An entity's key (add-record-keys design D4, add-composite-keys design D1). A surrogate or declared <c>id:</c>
/// has one part, the <c>id</c> field; a declared <c>key:</c> has two or more, in key order, all assigned.</summary>
/// <param name="Parts">The key fields in order.</param>
/// <param name="Source">Whether the key is the platform surrogate or declared.</param>
/// <param name="Type">The key's type; meaningful for a single-part key only (a composite key has no single type).</param>
/// <param name="Assigned">True when the application, not the database, gives the key on create.</param>
/// <param name="Generation">How the database fills a generated key; <see cref="KeyGeneration.None"/> for an assigned key.</param>
/// <param name="MaxLength">A string key's maximum length; null for other keys and for a composite key.</param>
public sealed record KeyDef(IReadOnlyList<FieldDef> Parts, KeySource Source, KeyType Type, bool Assigned,
    KeyGeneration Generation, int? MaxLength)
{
    readonly KeyType _type = Type;

    /// <summary>The key's type.</summary>
    /// <exception cref="InvalidOperationException">The key has more than one part: use <see cref="PartTypes"/>.</exception>
    public KeyType Type => Parts.Count == 1 ? _type
        : throw new InvalidOperationException($"The key has {Parts.Count} parts and no single type; use PartTypes.");

    /// <summary>The key of an entity without <c>id:</c>: an integer the database generates (identity), not assigned.</summary>
    public static KeyDef Surrogate(FieldDef id) =>
        new([id], KeySource.Surrogate, KeyType.Int, false, KeyGeneration.Identity, null);

    /// <summary>A declared composite key (<c>key: [a, b]</c>): two or more declared fields, each required and not computed,
    /// of type int, string with a maximum length, or a reference to a single-key entity; every part assigned, none generated.</summary>
    /// <exception cref="ArgumentException">Fewer than two parts, a repeated part, or a part that cannot be a key part.</exception>
    public static KeyDef Composite(IReadOnlyList<FieldDef> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        if (parts.Count < 2) throw new ArgumentException("A composite key needs at least two parts.", nameof(parts));
        if (parts.Select(p => p.Name).Distinct().Count() != parts.Count)
            throw new ArgumentException("A composite key names a part twice.", nameof(parts));
        foreach (var part in parts)
        {
            if (!part.Required || part.IsComputed)
                throw new ArgumentException($"Key part '{part.Name}' must be required and not computed.", nameof(parts));
            if (part is { Type: FieldType.String, Max: null })
                throw new ArgumentException($"Key part '{part.Name}' is a string and needs a maximum length.", nameof(parts));
            _ = PartTypeOf(part);
        }
        return new([.. parts], KeySource.Declared, KeyType.Int, true, KeyGeneration.None, null);
    }

    /// <summary>The key's only part.</summary>
    /// <exception cref="InvalidOperationException">The key has more than one part.</exception>
    public FieldDef Single => Parts.Count == 1 ? Parts[0]
        : throw new InvalidOperationException($"The key has {Parts.Count} parts; it is not a single key.");

    /// <summary>The type of each part, in key order: an int, string or id field's own type, or a reference's target key type.</summary>
    public IReadOnlyList<KeyType> PartTypes => Parts.Count == 1 ? [_type] : Parts.Select(PartTypeOf).ToArray();

    /// <summary>The key type a key part of this field has.</summary>
    /// <exception cref="ArgumentException">The field cannot be a key part.</exception>
    public static KeyType PartTypeOf(FieldDef part) => part.Type switch
    {
        FieldType.Id => part.KeyType,
        FieldType.Int => KeyType.Int,
        FieldType.String => KeyType.String,
        FieldType.Ref => part.Target!.KeyType,
        _ => throw new ArgumentException($"A {part.Type} field ('{part.Name}') cannot be a key part."),
    };
}
