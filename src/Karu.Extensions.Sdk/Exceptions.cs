namespace Karu.Extensions.Sdk;

/// <summary>Thrown when extension code, a test or an input names a field the entity does not have. The message names
/// the entity, suggests a close name (edit distance 2 or less, ignoring case) and lists the known fields in declaration
/// order: <c>Entity 'Catalogue.Product' has no field 'prise'. Did you mean 'price'? Known fields: id, sku, price.</c></summary>
public sealed class UnknownFieldException : KeyNotFoundException
{
    public UnknownFieldException(string entity, string field, IEnumerable<string> knownFields)
        : this(entity, field, knownFields.ToArray()) { }

    /// <summary>The same message for another owner: <paramref name="ownerKind"/> is the word before the quoted name, e.g.
    /// <c>Value object 'Customers.Address' has no field 'town'. Did you mean 'city'? Known fields: line1, city.</c></summary>
    public UnknownFieldException(string owner, string field, IEnumerable<string> knownFields, string ownerKind)
        : this(owner, field, knownFields.ToArray(), ownerKind) { }

    UnknownFieldException(string entity, string field, string[] known, string ownerKind = "Entity")
        : base(Format(ownerKind, entity, field, known, out var suggestion))
    {
        Entity = entity;
        Field = field;
        KnownFields = known;
        Suggestion = suggestion;
    }

    /// <summary>The entity's qualified name.</summary>
    public string Entity { get; }
    /// <summary>The name that was not found.</summary>
    public string Field { get; }
    /// <summary>The did-you-mean name, or null when no known field is close.</summary>
    public string? Suggestion { get; }
    /// <summary>The entity's fields in declaration order.</summary>
    public IReadOnlyList<string> KnownFields { get; }

    static string Format(string ownerKind, string entity, string field, string[] known, out string? suggestion)
    {
        suggestion = Suggest(field, known);
        var hint = suggestion is null ? "" : $" Did you mean '{suggestion}'?";
        return $"{ownerKind} '{entity}' has no field '{field}'.{hint} Known fields: {string.Join(", ", known)}.";
    }

    /// <summary>The known name closest to <paramref name="name"/> (ignoring case) within edit distance 2; the first in
    /// declaration order on a tie; null when none is that close.</summary>
    public static string? Suggest(string name, IEnumerable<string> known)
    {
        string? best = null;
        var bestDistance = int.MaxValue;
        foreach (var candidate in known)
        {
            var d = Distance(candidate.ToLowerInvariant(), name.ToLowerInvariant());
            if (d < bestDistance) (best, bestDistance) = (candidate, d);
        }
        return bestDistance <= 2 ? best : null;
    }

    static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
            for (var j = 1; j <= b.Length; j++)
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
        return d[a.Length, b.Length];
    }
}

/// <summary>Thrown when a field is read as the wrong type, a null is read as a type that cannot be null, or a value of
/// the wrong type is given for a field. Example: <c>Catalogue.Product.price is null; read it as Decimal? instead.</c></summary>
public sealed class FieldTypeException(string entity, string field, string message) : InvalidCastException(message)
{
    public string Entity { get; } = entity;
    public string Field { get; } = field;
}

/// <summary>Thrown when a calculation reads a computed field (calculations see only fields that are not computed), or
/// when a calculation's input holds a value for one. Example:
/// <c>Catalogue.Product.premium is calculated; calculations cannot read it.</c></summary>
public sealed class ComputedFieldException(string entity, string field, string message) : InvalidOperationException(message)
{
    public string Entity { get; } = entity;
    public string Field { get; } = field;
}

/// <summary>Thrown when JSON does not follow the wire format (a wrong JSON kind, a bad date, a malformed invocation
/// result).</summary>
public sealed class WireFormatException(string message) : FormatException(message);
