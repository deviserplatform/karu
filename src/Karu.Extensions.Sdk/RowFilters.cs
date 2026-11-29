using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Karu.Extensions.Sdk;

/// <summary>What a row filter knows about the request: the filtered entity's qualified name, the caller's user name
/// (null when there is none) and the caller's roles. Roles compare ordinally.</summary>
/// <param name="Entity">The filtered entity, e.g. <c>Catalogue.Product</c>.</param>
/// <param name="User">The caller's user name, or null.</param>
/// <param name="Roles">The caller's roles (empty for none, and for an unrestricted platform caller).</param>
public sealed record RowFilterContext(string Entity, string? User, IReadOnlySet<string> Roles)
{
    public string? Subject { get; init; }
    public string Entity { get; } = string.IsNullOrEmpty(Entity)
        ? throw new ArgumentException("A row filter context needs an entity.", nameof(Entity))
        : Entity;

    public IReadOnlySet<string> Roles { get; } = Copy(Roles);

    static IReadOnlySet<string> Copy(IReadOnlySet<string> roles)
    {
        ArgumentNullException.ThrowIfNull(roles, nameof(Roles));
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var role in roles)
        {
            ArgumentException.ThrowIfNullOrEmpty(role, nameof(Roles));
            set.Add(role);
        }
        return set;
    }

    /// <summary>True when the caller has exactly this role (ordinal comparison).</summary>
    public bool HasRole(string role)
    {
        ArgumentNullException.ThrowIfNull(role);
        return Roles.Contains(role);
    }
}

/// <summary>A value of a <see cref="Condition"/> comparison: string, int, long, decimal, bool, <see cref="DateOnly"/> or
/// <see cref="DateTime"/> (UTC; a local time is converted, an unspecified one is taken as UTC). Converts implicitly
/// from each of them, so <c>Condition.Ne("status", "Draft")</c> compiles.</summary>
public readonly struct ConditionValue
{
    internal const string DateTimeFormat = "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'";

    readonly object? _value;

    ConditionValue(object value) => _value = value;

    public static implicit operator ConditionValue(string value) => new(value ?? throw new ArgumentNullException(nameof(value), "A condition value is not null; use Condition.IsNull."));
    public static implicit operator ConditionValue(int value) => new(value);
    public static implicit operator ConditionValue(long value) => new(value);
    public static implicit operator ConditionValue(decimal value) => new(value);
    public static implicit operator ConditionValue(bool value) => new(value);
    public static implicit operator ConditionValue(DateOnly value) => new(value);
    public static implicit operator ConditionValue(DateTime value) => new(value.Kind switch
    {
        DateTimeKind.Local => value.ToUniversalTime(),
        DateTimeKind.Utc => value,
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    });

    internal void WriteTo(Utf8JsonWriter writer)
    {
        switch (_value)
        {
            case string s: writer.WriteStringValue(s); break;
            case int i: writer.WriteNumberValue(i); break;
            case long l: writer.WriteNumberValue(l); break;
            case decimal d: writer.WriteStringValue(d.ToString(CultureInfo.InvariantCulture)); break;
            case bool b: writer.WriteBooleanValue(b); break;
            case DateOnly day: writer.WriteStringValue(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)); break;
            case DateTime at: writer.WriteStringValue(at.ToString(DateTimeFormat, CultureInfo.InvariantCulture)); break;
            default: throw new InvalidOperationException("A condition value was not set.");
        }
    }
}

/// <summary>
/// A row filter's condition, built with the factories and serialized by <see cref="ToJson"/> in the explicit form of
/// the condition grammar (ADR-0002): <c>{"field":"status","op":"ne","value":"Draft"}</c>,
/// <c>{"all":[…]}</c>, <c>{"any":[…]}</c>, <c>{"not":{…}}</c>; <c>isNull</c> has no value and <c>in</c> a list. Decimals
/// are invariant strings (<c>"10.5"</c>), dates <c>yyyy-MM-dd</c>, datetimes ISO 8601 with <c>Z</c>, ints and longs
/// JSON numbers. The field is a field path (<c>status</c>, <c>brand.name</c>, <c>billing.city</c>); the platform checks
/// it against the model when it applies the filter, and a bad condition fails the request.
/// </summary>
public abstract record Condition
{
    private protected Condition() { }

    public static Condition Eq(string field, ConditionValue value) => new Compare(field, "eq", value);
    public static Condition Ne(string field, ConditionValue value) => new Compare(field, "ne", value);
    public static Condition Lt(string field, ConditionValue value) => new Compare(field, "lt", value);
    public static Condition Le(string field, ConditionValue value) => new Compare(field, "le", value);
    public static Condition Gt(string field, ConditionValue value) => new Compare(field, "gt", value);
    public static Condition Ge(string field, ConditionValue value) => new Compare(field, "ge", value);

    /// <summary>Case-insensitive (ASCII) substring test on a string field.</summary>
    public static Condition Contains(string field, string value) => new Compare(field, "contains", value);

    /// <summary>Case-insensitive (ASCII) prefix test on a string field.</summary>
    public static Condition StartsWith(string field, string value) => new Compare(field, "startsWith", value);

    public static Condition IsNull(string field) => new Compare(field, "isNull", null);

    /// <summary>The field equals one of the values. At least one value.</summary>
    public static Condition In(string field, params ConditionValue[] values) =>
        new Compare(field, "in", null, (ConditionValue[])(values ?? throw new ArgumentNullException(nameof(values))).Clone());
    public static Condition In(string field, IEnumerable<string> values) => In(field, Each(values, v => (ConditionValue)v));
    public static Condition In(string field, IEnumerable<int> values) => In(field, Each(values, v => (ConditionValue)v));
    public static Condition In(string field, IEnumerable<long> values) => In(field, Each(values, v => (ConditionValue)v));
    public static Condition In(string field, IEnumerable<decimal> values) => In(field, Each(values, v => (ConditionValue)v));
    public static Condition In(string field, IEnumerable<DateOnly> values) => In(field, Each(values, v => (ConditionValue)v));
    public static Condition In(string field, IEnumerable<DateTime> values) => In(field, Each(values, v => (ConditionValue)v));

    /// <summary>Every condition holds. At least one.</summary>
    public static Condition All(params Condition[] conditions) => new Group("all", conditions);
    public static Condition All(IEnumerable<Condition> conditions) => All(Array(conditions));

    /// <summary>At least one condition holds. At least one given.</summary>
    public static Condition Any(params Condition[] conditions) => new Group("any", conditions);
    public static Condition Any(IEnumerable<Condition> conditions) => Any(Array(conditions));

    public static Condition Not(Condition condition) => new Negation(condition);

    /// <summary>The condition as compact JSON text in the explicit form.</summary>
    public string ToJson()
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, WireFormat.WriterOptions)) WriteTo(writer);
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>The condition as a JSON tree (the explicit form).</summary>
    public JsonNode ToJsonNode() => JsonNode.Parse(ToJson())!;

    public sealed override string ToString() => ToJson();

    public abstract void WriteTo(Utf8JsonWriter writer);

    static ConditionValue[] Each<T>(IEnumerable<T> values, Func<T, ConditionValue> convert)
    {
        ArgumentNullException.ThrowIfNull(values);
        return values.Select(convert).ToArray();
    }

    static Condition[] Array(IEnumerable<Condition> conditions)
    {
        ArgumentNullException.ThrowIfNull(conditions);
        return conditions.ToArray();
    }

    sealed record Compare : Condition
    {
        readonly string _field, _op;
        readonly ConditionValue? _value;
        readonly ConditionValue[]? _list;

        internal Compare(string field, string op, ConditionValue? value, ConditionValue[]? list = null)
        {
            if (string.IsNullOrEmpty(field)) throw new ArgumentException("A condition needs a field name.", nameof(field));
            if (list is not null)
            {
                if (list.Length == 0) throw new ArgumentException($"'in' on '{field}' needs at least one value.", nameof(list));
            }
            _field = field;
            _op = op;
            _value = value;
            _list = list;
        }

        public override void WriteTo(Utf8JsonWriter writer)
        {
            writer.WriteStartObject();
            writer.WriteString("field", _field);
            writer.WriteString("op", _op);
            if (_list is not null)
            {
                writer.WriteStartArray("value");
                foreach (var v in _list) v.WriteTo(writer);
                writer.WriteEndArray();
            }
            else if (_value is { } one)
            {
                writer.WritePropertyName("value");
                one.WriteTo(writer);
            }
            writer.WriteEndObject();
        }
    }

    sealed record Group : Condition
    {
        readonly string _key;
        readonly Condition[] _items;

        internal Group(string key, Condition[] items)
        {
            ArgumentNullException.ThrowIfNull(items);
            if (items.Length == 0) throw new ArgumentException($"'{key}' needs at least one condition.", nameof(items));
            if (items.Any(i => i is null)) throw new ArgumentNullException(nameof(items), $"'{key}' holds a null condition.");
            _key = key;
            _items = (Condition[])items.Clone();
        }

        public override void WriteTo(Utf8JsonWriter writer)
        {
            writer.WriteStartObject();
            writer.WriteStartArray(_key);
            foreach (var item in _items) item.WriteTo(writer);
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
    }

    sealed record Negation : Condition
    {
        readonly Condition _inner;

        internal Negation(Condition inner) => _inner = inner ?? throw new ArgumentNullException(nameof(inner));

        public override void WriteTo(Utf8JsonWriter writer)
        {
            writer.WriteStartObject();
            writer.WritePropertyName("not");
            _inner.WriteTo(writer);
            writer.WriteEndObject();
        }
    }
}
