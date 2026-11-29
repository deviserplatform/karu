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
    readonly Dictionary<string, Func<IReadOnlyDictionary<string, object?>, long>> creates = [];
    readonly Dictionary<string, Action<long, IReadOnlyDictionary<string, object?>>> commands = [];
    string? failure;
    long nextId;

    internal FakeHandlerData(ContractDef contract)
    {
        feature = contract.QualifiedName[..contract.QualifiedName.LastIndexOf('.')];
        grants = contract.Data ?? new([], [], []);
    }

    public List<(string Entity, IReadOnlyDictionary<string, object?> Values)> Creates { get; } = [];
    public List<(string Command, long Id, IReadOnlyDictionary<string, object?> Input)> Calls { get; } = [];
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
    public FakeHandlerData OnCreate(string name, Func<IReadOnlyDictionary<string, object?>, long> answer)
    {
        creates[Require(name, grants.Creates)] = answer;
        return this;
    }
    public FakeHandlerData OnRun(string name, Action<long, IReadOnlyDictionary<string, object?>> answer)
    {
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
    public long Create(string entity, IReadOnlyDictionary<string, object?> values) => Guard(() =>
    {
        var name = Require(entity, grants.Creates);
        Creates.Add((name, values));
        return creates.TryGetValue(name, out var answer) ? answer(values) : ++nextId;
    });
    public void Run(string command, long id, IReadOnlyDictionary<string, object?>? input = null) => Guard(() =>
    {
        var name = Require(command, grants.Commands);
        var values = input ?? new Dictionary<string, object?>();
        Calls.Add((name, id, values));
        if (commands.TryGetValue(name, out var answer)) answer(id, values);
        return true;
    });
}
