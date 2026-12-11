using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;

namespace Karu.Extensions.Sdk;

/// <summary>The type of one part of a record key.</summary>
public enum RecordKeyPartType { Integer, Uuid, String }

/// <summary>The key of a record: one part (an integer, a uuid or a string) or, later, several. Every key has exactly one
/// canonical <see cref="Text"/>, and <see cref="TryParse(string?, RecordKeyPartType, out RecordKey?)"/> accepts only that
/// text, so one key never has two accepted forms. Integer keys are positive (at least 1).</summary>
public sealed class RecordKey : IEquatable<RecordKey>
{
    readonly RecordKeyPartType[] _types;
    readonly object[] _parts;

    RecordKey(RecordKeyPartType[] types, object[] parts)
    {
        _types = types;
        _parts = parts;
        Types = Array.AsReadOnly(types);
        Parts = Array.AsReadOnly(parts);
        Text = types.Length == 1 ? PartText(types[0], parts[0]) : string.Join(',', parts.Select((p, i) => Escape(PartText(types[i], p))));
    }

    /// <summary>The part types in order.</summary>
    public IReadOnlyList<RecordKeyPartType> Types { get; }
    /// <summary>The part values in order: <see cref="long"/>, <see cref="Guid"/> or <see cref="string"/>.</summary>
    public IReadOnlyList<object> Parts { get; }
    /// <summary>True for a key of more than one part.</summary>
    public bool IsComposite => _parts.Length > 1;
    /// <summary>The canonical text; <see cref="ToString"/> returns it.</summary>
    public string Text { get; }

    /// <summary>An integer key.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is below 1.</exception>
    public static RecordKey Of(long value) => new([RecordKeyPartType.Integer], [CheckInt(value)]);

    /// <summary>A uuid key; <see cref="Guid.Empty"/> is allowed. The text is lowercase with hyphens.</summary>
    public static RecordKey Of(Guid value) => new([RecordKeyPartType.Uuid], [value]);

    /// <summary>A string key, taken as is (no trimming, no normalization).</summary>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="value"/> is empty.</exception>
    public static RecordKey Of(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (value.Length == 0) throw new ArgumentException("A string record key cannot be empty.", nameof(value));
        return new([RecordKeyPartType.String], [value]);
    }

    /// <summary>A key from parts: each a <see cref="long"/>, <see cref="int"/>, <see cref="Guid"/>, <see cref="string"/> or
    /// a single-part <see cref="RecordKey"/>. One part gives a single key.</summary>
    /// <exception cref="ArgumentException">No part, a null part, a part of another type, a composite key as a part, or an
    /// empty string part.</exception>
    /// <exception cref="ArgumentOutOfRangeException">An integer part below 1.</exception>
    public static RecordKey Of(params object[] parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        if (parts.Length == 0) throw new ArgumentException("A record key needs at least one part.", nameof(parts));
        var types = new RecordKeyPartType[parts.Length];
        var values = new object[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            var part = parts[i];
            if (part is RecordKey { IsComposite: false } single) part = single._parts[0];
            switch (part)
            {
                case long l: types[i] = RecordKeyPartType.Integer; values[i] = CheckInt(l); break;
                case int n: types[i] = RecordKeyPartType.Integer; values[i] = CheckInt(n); break;
                case Guid g: types[i] = RecordKeyPartType.Uuid; values[i] = g; break;
                case string s:
                    if (s.Length == 0) throw new ArgumentException($"Part {i + 1} of a record key cannot be an empty string.", nameof(parts));
                    types[i] = RecordKeyPartType.String; values[i] = s; break;
                case RecordKey:
                    throw new ArgumentException($"Part {i + 1} of a record key cannot be a composite key.", nameof(parts));
                default:
                    throw new ArgumentException($"Part {i + 1} of a record key must be a long, int, Guid, string or single-part RecordKey, not {part?.GetType().Name ?? "null"}.", nameof(parts));
            }
        }
        return new(types, values);
    }

    /// <summary>Parses the canonical text of a single key of <paramref name="type"/>; false for any other text.</summary>
    public static bool TryParse(string? text, RecordKeyPartType type, [NotNullWhen(true)] out RecordKey? key)
    {
        key = null;
        if (text == null || !TryPart(text, type, out var value)) return false;
        key = new([type], [value]);
        return true;
    }

    /// <summary>Parses the canonical text of a key with the given part types. One type means a single key; several mean a
    /// composite key whose parts are joined with commas (<c>%</c> is written <c>%25</c> and <c>,</c> <c>%2C</c> inside a part).
    /// False for a wrong part count, any other <c>%</c> sequence, an empty part or a non-canonical part.</summary>
    public static bool TryParse(string? text, IReadOnlyList<RecordKeyPartType> types, [NotNullWhen(true)] out RecordKey? key)
    {
        key = null;
        if (text == null || types == null || types.Count == 0) return false;
        if (types.Count == 1) return TryParse(text, types[0], out key);
        var pieces = text.Split(',');
        if (pieces.Length != types.Count) return false;
        var values = new object[pieces.Length];
        for (var i = 0; i < pieces.Length; i++)
            if (!TryUnescape(pieces[i], out var part) || !TryPart(part, types[i], out values[i]!)) return false;
        key = new([.. types], values);
        return true;
    }

    /// <summary>Parses the canonical text of a single key.</summary>
    /// <exception cref="FormatException">The text is not the canonical text of a key of <paramref name="type"/>.</exception>
    public static RecordKey Parse(string text, RecordKeyPartType type) =>
        TryParse(text, type, out var key) ? key : throw new FormatException($"'{text}' is not a valid {Describe(type)} record key.");

    /// <summary>The value of an integer key.</summary>
    /// <exception cref="InvalidCastException">The key is not a single integer key; the message names its type.</exception>
    public long AsInt64() => _types is [RecordKeyPartType.Integer] ? (long)_parts[0] : throw NotA("an integer");

    /// <summary>The value of a uuid key.</summary>
    /// <exception cref="InvalidCastException">The key is not a single uuid key; the message names its type.</exception>
    public Guid AsGuid() => _types is [RecordKeyPartType.Uuid] ? (Guid)_parts[0] : throw NotA("a uuid");

    /// <summary>The value of a string key.</summary>
    /// <exception cref="InvalidCastException">The key is not a single string key; the message names its type.</exception>
    public string AsString() => _types is [RecordKeyPartType.String] ? (string)_parts[0] : throw NotA("a string");

    public static implicit operator RecordKey(long value) => Of(value);

    /// <exception cref="InvalidCastException">The key is not an integer key.</exception>
    public static implicit operator long(RecordKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return key.AsInt64();
    }

    public bool Equals(RecordKey? other) =>
        other is not null && _types.AsSpan().SequenceEqual(other._types) && string.Equals(Text, other.Text, StringComparison.Ordinal);

    public override bool Equals(object? obj) => obj is RecordKey other && Equals(other);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var t in _types) hash.Add(t);
        hash.Add(Text, StringComparer.Ordinal);
        return hash.ToHashCode();
    }

    public static bool operator ==(RecordKey? left, RecordKey? right) => left is null ? right is null : left.Equals(right);
    public static bool operator !=(RecordKey? left, RecordKey? right) => !(left == right);

    public override string ToString() => Text;

    InvalidCastException NotA(string wanted) =>
        new($"The record key '{Text}' is {KeyKind()} and cannot be read as {wanted} key.");

    string KeyKind() => _types.Length > 1
        ? "a composite key"
        : _types[0] switch { RecordKeyPartType.Integer => "an integer key", RecordKeyPartType.Uuid => "a uuid key", _ => "a string key" };

    static string Describe(RecordKeyPartType type) => type switch
    {
        RecordKeyPartType.Integer => "integer",
        RecordKeyPartType.Uuid => "uuid",
        _ => "string",
    };

    static long CheckInt(long value) =>
        value >= 1 ? value : throw new ArgumentOutOfRangeException(nameof(value), value, "An integer record key must be at least 1.");

    static string PartText(RecordKeyPartType type, object value) => type switch
    {
        RecordKeyPartType.Integer => ((long)value).ToString(CultureInfo.InvariantCulture),
        RecordKeyPartType.Uuid => ((Guid)value).ToString("D", CultureInfo.InvariantCulture),
        _ => (string)value,
    };

    static string Escape(string part) => part.Replace("%", "%25", StringComparison.Ordinal).Replace(",", "%2C", StringComparison.Ordinal);

    static bool TryUnescape(string piece, out string part)
    {
        part = piece;
        if (piece.IndexOf('%') < 0) return true;
        var sb = new StringBuilder(piece.Length);
        for (var i = 0; i < piece.Length; i++)
        {
            if (piece[i] != '%') { sb.Append(piece[i]); continue; }
            if (i + 3 > piece.Length) return false;
            var hex = piece.AsSpan(i + 1, 2);
            if (hex.SequenceEqual("25")) sb.Append('%');
            else if (hex.SequenceEqual("2C")) sb.Append(',');
            else return false;
            i += 2;
        }
        part = sb.ToString();
        return true;
    }

    static bool TryPart(string text, RecordKeyPartType type, [NotNullWhen(true)] out object? value)
    {
        value = null;
        switch (type)
        {
            case RecordKeyPartType.Integer:
                if (text.Length is 0 or > 19 || text[0] is < '1' or > '9') return false;
                foreach (var c in text) if (c is < '0' or > '9') return false;
                if (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var l)) return false;
                value = l;
                return true;
            case RecordKeyPartType.Uuid:
                if (!IsCanonicalUuid(text) || !Guid.TryParseExact(text, "D", out var g)) return false;
                value = g;
                return true;
            case RecordKeyPartType.String:
                if (text.Length == 0) return false;
                value = text;
                return true;
            default:
                return false;
        }
    }

    static bool IsCanonicalUuid(string text)
    {
        if (text.Length != 36) return false;
        for (var i = 0; i < 36; i++)
        {
            var c = text[i];
            if (i is 8 or 13 or 18 or 23) { if (c != '-') return false; }
            else if (c is not ((>= '0' and <= '9') or (>= 'a' and <= 'f'))) return false;
        }
        return true;
    }
}
