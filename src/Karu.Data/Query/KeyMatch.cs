using Karu.Data.Dialect;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Data.Query;

/// <summary>
/// The condition "this row has this key" for a key of any number of parts (add-composite-keys design D3), shared by
/// <see cref="QueryResolver"/> and <see cref="ChildQueries"/>. A single-part key is one <see cref="RCompare"/> (the SQL
/// of every single-key query, unchanged); a composite key is an <see cref="RAll"/> of one equality per part, in key order.
/// </summary>
/// <remarks>The column of a part is resolved by the caller (a <see cref="QueryResolver"/> scope, or the root alias of a
/// child query), so this type does not depend on the resolver's private scope.</remarks>
public static class KeyMatch
{
    /// <summary>The condition that a row of <paramref name="entity"/> has key <paramref name="id"/>.</summary>
    /// <param name="column">The resolved column of a key part of <paramref name="entity"/>.</param>
    /// <param name="values">Converts a uuid or string part to storage form; required for any non-integer part.</param>
    /// <exception cref="InvalidCastException"><paramref name="id"/> does not have the key's parts or part types.</exception>
    public static RCondition Match(Func<FieldDef, ResolvedField> column, EntityDef entity, RecordKey id, IValueConverter? values)
    {
        ArgumentNullException.ThrowIfNull(column);
        ArgumentNullException.ThrowIfNull(entity);
        var key = entity.Key;
        var stored = StoredParts(key, id, values);
        if (key.Parts.Count == 1) return new RCompare(column(key.Parts[0]), Op.Eq, stored[0]);
        return new RAll(key.Parts.Select((p, i) => (RCondition)new RCompare(column(p), Op.Eq, stored[i])).ToList());
    }

    /// <summary>
    /// As <see cref="Match(Func{FieldDef, ResolvedField}, EntityDef, RecordKey, IValueConverter?)"/> for a read of the
    /// children of one owner (design D5): the part of the key that is the owner reference is bound from
    /// <paramref name="ownerStored"/> when <paramref name="id"/> holds every part but the owner's; when it holds every part,
    /// all are bound from it, and a different owner part than <paramref name="ownerStored"/> adds a second, contradicting
    /// equality (so the row is not owned). When the owner is not a key part its equality is added
    /// first, as a child read always filters on the owner.
    /// </summary>
    /// <param name="ownerStored">The owner key in storage form (as the owner column holds it).</param>
    public static RCondition Match(Func<FieldDef, ResolvedField> column, EntityDef entity, FieldDef owner, object ownerStored,
        RecordKey id, IValueConverter? values)
    {
        ArgumentNullException.ThrowIfNull(column);
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(owner);
        var key = entity.Key;
        var ownerIndex = key.Parts.ToList().FindIndex(p => ReferenceEquals(p, owner) || p.Name == owner.Name);
        var withoutOwner = ownerIndex >= 0 && id.Parts.Count == key.Parts.Count - 1;
        var conditions = new List<RCondition>();
        if (ownerIndex < 0) conditions.Add(new RCompare(column(owner), Op.Eq, ownerStored));
        else if (!withoutOwner && id.Parts.Count != key.Parts.Count)
            throw new InvalidCastException($"The record key '{id.Text}' has {id.Parts.Count} parts, not {key.Parts.Count}.");

        var given = withoutOwner ? PartsOf(key, id, ownerIndex, values) : StoredParts(key, id, values);
        for (var i = 0; i < key.Parts.Count; i++)
        {
            var value = i == ownerIndex && withoutOwner ? ownerStored : given[i];
            conditions.Add(new RCompare(column(key.Parts[i]), Op.Eq, value));
            // A full key that names another owner than the one asked for matches nothing: say so with a second equality.
            if (i == ownerIndex && !withoutOwner && !Equals(value, ownerStored))
                conditions.Add(new RCompare(column(key.Parts[i]), Op.Eq, ownerStored));
        }
        return conditions.Count == 1 ? conditions[0] : new RAll(conditions);
    }

    /// <summary>The storage form of each part of <paramref name="id"/>, in key order: the raw <see cref="long"/> of an
    /// integer part, else the converter's value.</summary>
    internal static IReadOnlyList<object> StoredParts(KeyDef key, RecordKey id, IValueConverter? values)
    {
        var raw = KeyValues.RawParts(key, id);
        var stored = new object[raw.Count];
        for (var i = 0; i < stored.Length; i++) stored[i] = Stored(key.Parts[i], key.PartTypes[i], raw[i], values);
        return stored;
    }

    private static object[] PartsOf(KeyDef key, RecordKey id, int skip, IValueConverter? values)
    {
        // The key without its owner part: the remaining parts of id fill the other positions in order.
        var types = key.PartTypes.Where((_, i) => i != skip).ToList();
        var fields = key.Parts.Where((_, i) => i != skip).ToList();
        var result = new object[key.Parts.Count];
        for (var j = 0; j < fields.Count; j++)
        {
            var type = types[j];
            if (id.Types[j] != KeyValues.PartType(type))
                throw new InvalidCastException($"Part {j + 1} of the record key '{id.Text}' is not a {type.ToString().ToLowerInvariant()} key part.");
            var raw = type switch { KeyType.Int => (object)(long)id.Parts[j], KeyType.Uuid => ((Guid)id.Parts[j]).ToString("D"), _ => (string)id.Parts[j] };
            var at = j < skip ? j : j + 1;
            result[at] = Stored(fields[j], type, raw, values);
        }
        return result;
    }

    private static object Stored(FieldDef field, KeyType type, object raw, IValueConverter? values)
    {
        if (type == KeyType.Int) return raw;
        if (values is null) throw new ArgumentNullException(nameof(values), $"A {type.ToString().ToLowerInvariant()} key needs the value converter.");
        return values.ToDb(field, raw)!;
    }
}
