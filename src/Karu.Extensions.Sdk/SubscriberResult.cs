using System.Collections.ObjectModel;

namespace Karu.Extensions.Sdk;

/// <summary>One write an event subscriber asks for: a <see cref="CreateWrite"/> or a <see cref="RunWrite"/>. Names may
/// be unqualified (the subscriber's own feature) or qualified; the invoker qualifies and checks them.</summary>
public abstract record SubscriberWrite
{
    private protected SubscriberWrite() { }

    private protected static IReadOnlyDictionary<string, object?> Copy(IReadOnlyDictionary<string, object?>? values, string paramName)
    {
        if (values is null) return Empty;
        var copy = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (name, value) in values)
        {
            if (string.IsNullOrEmpty(name)) throw new ArgumentException("A write's value needs a field name.", paramName);
            copy.Add(name, value);
        }
        return new ReadOnlyDictionary<string, object?>(copy);
    }

    static readonly IReadOnlyDictionary<string, object?> Empty = new ReadOnlyDictionary<string, object?>(new Dictionary<string, object?>());

    private protected static string Name(string name, string what, string paramName) =>
        string.IsNullOrEmpty(name) ? throw new ArgumentException($"A {what} write needs a name.", paramName) : name;
}

/// <summary>Create a record of <see cref="Entity"/> with these field values (in order). Values take the types of
/// <see cref="HandlerResult"/>'s changes.</summary>
public sealed record CreateWrite : SubscriberWrite
{
    public CreateWrite(string Entity, IReadOnlyDictionary<string, object?> Values)
    {
        ArgumentNullException.ThrowIfNull(Values);
        this.Entity = Name(Entity, "create", nameof(Entity));
        this.Values = Copy(Values, nameof(Values));
    }

    /// <summary>The entity, e.g. <c>PriceChange</c> or <c>Catalogue.PriceChange</c>.</summary>
    public string Entity { get; }
    public IReadOnlyDictionary<string, object?> Values { get; }
}

/// <summary>Run the custom command <see cref="Command"/> on the record with key <see cref="Key"/> of its entity, with these
/// input values (in order; empty when the command has no input).</summary>
public sealed record RunWrite : SubscriberWrite
{
    public RunWrite(string Command, RecordKey Key, IReadOnlyDictionary<string, object?>? Input = null)
    {
        ArgumentNullException.ThrowIfNull(Key);
        this.Command = Name(Command, "run", nameof(Command));
        this.Key = Key;
        this.Input = Copy(Input, nameof(Input));
    }

    /// <summary>Run on an integer-keyed record (an int id has its own constructor, so it is not ambiguous).</summary>
    public RunWrite(string Command, int Id, IReadOnlyDictionary<string, object?>? Input = null)
        : this(Command, RecordKey.Of((long)Id), Input) { }

    /// <summary>Run on an integer-keyed record.</summary>
    public RunWrite(string Command, long Id, IReadOnlyDictionary<string, object?>? Input = null)
        : this(Command, RecordKey.Of(Id), Input) { }

    /// <summary>The command, e.g. <c>AdjustStock</c> or <c>Inventory.AdjustStock</c>.</summary>
    public string Command { get; }
    /// <summary>The key of the record the command runs on.</summary>
    public RecordKey Key { get; }
    /// <summary>The key as a <see cref="long"/> for an integer key; throws <see cref="InvalidOperationException"/> naming
    /// <see cref="Key"/> for a uuid or string key.</summary>
    public long Id => KeyText.AsLong(Key, Command);
    public IReadOnlyDictionary<string, object?> Input { get; }

    protected override bool PrintMembers(System.Text.StringBuilder builder)
    {
        builder.Append("Command = ").Append(Command).Append(", ").Append(Key.Types is [RecordKeyPartType.Integer] ? "Id = " : "Key = ")
            .Append(Key.Text).Append(", Input = ").Append(Input);
        return true;
    }
}

/// <summary>
/// The outcome of an event subscriber (immutable): valid with zero or more writes in order, or a refusal with a
/// message. A refused result has no writes.
/// </summary>
public sealed class SubscriberResult
{
    SubscriberResult(IReadOnlyList<SubscriberWrite> writes, string? refusal)
    {
        Writes = writes;
        Refusal = refusal;
    }

    /// <summary>Valid, with no writes.</summary>
    public static SubscriberResult Ok { get; } = new([], null);

    /// <summary>A new valid result with a create write appended. Throws <see cref="InvalidOperationException"/> on a
    /// refusal.</summary>
    public SubscriberResult Create(string entity, IReadOnlyDictionary<string, object?> values) =>
        Append(new CreateWrite(entity, values));

    /// <summary>A new valid result with a command run appended. Throws <see cref="InvalidOperationException"/> on a
    /// refusal.</summary>
    public SubscriberResult Run(string command, long id, IReadOnlyDictionary<string, object?>? input = null) =>
        Append(new RunWrite(command, id, input));

    /// <summary>As the <see cref="long"/> overload, for an int id (an overload of its own, so that an int argument is not
    /// ambiguous between the <see cref="long"/> and <see cref="RecordKey"/> overloads).</summary>
    public SubscriberResult Run(string command, int id, IReadOnlyDictionary<string, object?>? input = null) =>
        Append(new RunWrite(command, RecordKey.Of((long)id), input));

    /// <summary>A new valid result with a command run appended on the record with this key (an integer, uuid or string
    /// key). Throws <see cref="InvalidOperationException"/> on a refusal.</summary>
    public SubscriberResult Run(string command, RecordKey key, IReadOnlyDictionary<string, object?>? input = null) =>
        Append(new RunWrite(command, key, input));

    /// <summary>A refusal with this message: the whole request is rolled back and answers 422 <c>subscriber</c>.</summary>
    public static SubscriberResult Fail(string message)
    {
        ArgumentException.ThrowIfNullOrEmpty(message);
        return new([], message);
    }

    SubscriberResult Append(SubscriberWrite write)
    {
        if (!Valid) throw new InvalidOperationException("A refused subscriber result has no writes.");
        return new([.. Writes, write], null);
    }

    /// <summary>True when the subscriber did not refuse.</summary>
    public bool Valid => Refusal is null;

    /// <summary>The writes in order; empty on a refusal.</summary>
    public IReadOnlyList<SubscriberWrite> Writes { get; }

    /// <summary>The refusal message; null when valid.</summary>
    public string? Refusal { get; }
}
