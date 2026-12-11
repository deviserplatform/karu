using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Extensions.Testing;

/// <summary>Canned transaction operations for a handler test. Enforces its declared capabilities and records writes.</summary>
public sealed class FakeHandlerData
    : IHandlerData
{
    readonly string feature;
    readonly HandlerDataDef grants;
    readonly Dictionary<string, Func<IReadOnlyDictionary<string, object?>, IEnumerable<EntityRecord>>> queries = [];
    readonly Dictionary<string, Func<IReadOnlyDictionary<string, object?>, RecordKey>> creates = [];
    readonly Dictionary<string, Action<RecordKey, IReadOnlyDictionary<string, object?>>> commands = [];
    string? failure;
    long nextId;

    internal FakeHandlerData(ContractDef contract)
    {
        feature = contract.QualifiedName[..contract.QualifiedName.LastIndexOf('.')];
        grants = contract.Data ?? new([], [], []);
    }

    public List<(string Entity, IReadOnlyDictionary<string, object?> Values)> Creates { get; } = [];
    /// <summary>The commands run on integer-keyed records, in order (see <see cref="KeyCalls"/> for every run).</summary>
    public List<(string Command, long Id, IReadOnlyDictionary<string, object?> Input)> Calls { get; } = [];
    /// <summary>Every command run, in order, with the key of the record it ran on (an integer, uuid or string key).</summary>
    public List<(string Command, RecordKey Key, IReadOnlyDictionary<string, object?> Input)> KeyCalls { get; } = [];
    /// <summary>The key each create returned, in order (parallel to <see cref="Creates"/>).</summary>
    public List<RecordKey> CreatedKeys { get; } = [];
    public List<(string Query, IReadOnlyDictionary<string, object?> Parameters, int Page, int Size)> QueryCalls { get; } = [];
    string Qualified(string name) => name.Contains('.') ? name : feature + "." + name;
    string Require(string name, IReadOnlyList<string> allowed)
    {
        if (failure is not null) throw new HandlerDataException(failure);
        var qualified = Qualified(name);
        if (!allowed.Contains(qualified)) throw new HandlerDataException(failure = $"Undeclared data capability '{qualified}'.");
        return qualified;
    }
    T Guard<T>(Func<T> action)
    {
        try { return action(); }
        catch (Exception error) { failure ??= error.Message; throw new HandlerDataException(failure); }
    }

    public FakeHandlerData OnQuery(string name, IEnumerable<EntityRecord> rows)
    {
        var canned = rows.ToArray();
        return OnQuery(name, _ => canned);
    }
    public FakeHandlerData OnQuery(string name, Func<IReadOnlyDictionary<string, object?>, IEnumerable<EntityRecord>> answer)
    {
        queries[Require(name, grants.Queries)] = answer;
        return this;
    }
    /// <summary>Sets the key a create of <paramref name="name"/> returns (a <see cref="long"/> converts to an integer key).</summary>
    public FakeHandlerData OnCreate(string name, Func<IReadOnlyDictionary<string, object?>, RecordKey> answer)
    {
        creates[Require(name, grants.Creates)] = answer;
        return this;
    }
    /// <summary>Sets what a run of <paramref name="name"/> does, given the record's id (integer-keyed records only; a run
    /// on another key throws <see cref="InvalidCastException"/>).</summary>
    public FakeHandlerData OnRun(string name, Action<long, IReadOnlyDictionary<string, object?>> answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        commands[Require(name, grants.Commands)] = (key, values) => answer(key.AsInt64(), values);
        return this;
    }
    /// <summary>Sets what a run of <paramref name="name"/> does, given the record's key. It has its own name because a lambda
    /// would be ambiguous between the two <c>OnRun</c> delegate types.</summary>
    public FakeHandlerData OnRunKey(string name, Action<RecordKey, IReadOnlyDictionary<string, object?>> answer)
    {
        ArgumentNullException.ThrowIfNull(answer);
        commands[Require(name, grants.Commands)] = answer;
        return this;
    }
    public HandlerQueryResult Query(string query, IReadOnlyDictionary<string, object?>? parameters = null, int page = 1, int size = 100) => Guard(() =>
    {
        var name = Require(query, grants.Queries);
        if (page < 1 || size is < 1 or > 100) throw new HandlerDataException("Invalid query pagination.");
        var input = parameters ?? new Dictionary<string, object?>();
        QueryCalls.Add((name, input, page, size));
        var rows = queries.TryGetValue(name, out var answer) ? answer(input).ToArray() : [];
        return new HandlerQueryResult(rows.Skip((page - 1) * size).Take(size).ToArray(), rows.Length);
    });
    public RecordKey Create(string entity, IReadOnlyDictionary<string, object?> values) => Guard(() =>
    {
        var name = Require(entity, grants.Creates);
        Creates.Add((name, values));
        var key = creates.TryGetValue(name, out var answer) ? answer(values) : RecordKey.Of(++nextId);
        CreatedKeys.Add(key);
        return key;
    });
    public void Run(string command, RecordKey key, IReadOnlyDictionary<string, object?>? input = null) => Guard(() =>
    {
        ArgumentNullException.ThrowIfNull(key);
        var name = Require(command, grants.Commands);
        var values = input ?? new Dictionary<string, object?>();
        KeyCalls.Add((name, key, values));
        if (key.Types is [RecordKeyPartType.Integer]) Calls.Add((name, (long)key.Parts[0], values));
        if (commands.TryGetValue(name, out var answer)) answer(key, values);
        return true;
    });
    /// <summary>Runs a command on an integer-keyed record (the <see cref="RecordKey"/> overload does the work).</summary>
    public void Run(string command, long id, IReadOnlyDictionary<string, object?>? input = null) => Run(command, RecordKey.Of(id), input);
    /// <summary>Runs a command on an integer-keyed record, from an int id.</summary>
    public void Run(string command, int id, IReadOnlyDictionary<string, object?>? input = null) => Run(command, RecordKey.Of((long)id), input);
}
