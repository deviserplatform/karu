using System.Globalization;
using System.Text.Json;
using Dapper;
using Karu.Data.Query;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Data.Records;

/// <summary>Service capabilities bound to one handler, on the root connection and transaction.</summary>
internal sealed class HandlerData(SaveScope scope, ContractDef contract) : IHandlerData
{
    SavePipeline Pipeline => scope.Pipeline;
    string Qualified(string name) => name.Contains('.') ? name : contract.QualifiedName[..contract.QualifiedName.LastIndexOf('.')] + "." + name;

    string Require(string name, IReadOnlyList<string>? allowed)
    {
        if (scope.Request.DataFailure is { } failure) throw new HandlerDataException(failure);
        var qualified = Qualified(name);
        if (allowed?.Contains(qualified) != true) Fail($"'{qualified}' is not declared in the data capabilities of {contract.QualifiedName}.");
        return qualified;
    }

    void Fail(string message)
    {
        scope.Request.DataFailure ??= message;
        throw new HandlerDataException(message);
    }

    SaveScope Nested()
    {
        if (scope.Depth >= 5) Fail("Handler data nesting exceeds five levels.");
        return scope.Nested().AsTrustedPlatform();
    }

    T Guard<T>(Func<T> operation)
    {
        try { return operation(); }
        catch (Exception error)
        {
            scope.Request.DataFailure ??= error is HandlerDataException ? error.Message : "A nested data operation failed.";
            throw new HandlerDataException(scope.Request.DataFailure);
        }
    }

    public HandlerQueryResult Query(string query, IReadOnlyDictionary<string, object?>? parameters = null, int page = 1, int size = 100)
        => Guard(() => QueryCore(query, parameters, page, size));
    public RecordKey Create(string entity, IReadOnlyDictionary<string, object?> values) => Guard(() => CreateCore(entity, values));
    public void Run(string command, RecordKey key, IReadOnlyDictionary<string, object?>? input = null)
        => Guard(() => { RunCore(command, key, input); return true; });
    public void Run(string command, long id, IReadOnlyDictionary<string, object?>? input = null)
        => Run(command, RecordKey.Of(id), input);

    HandlerQueryResult QueryCore(string query, IReadOnlyDictionary<string, object?>? parameters = null, int page = 1, int size = 100)
    {
        var name = Require(query, contract.Data?.Queries);
        var definition = Pipeline.Model.Queries.FirstOrDefault(q => q.QualifiedName == name);
        if (definition is null) { Fail($"Unknown YAML query '{name}'."); return null!; }
        var request = new ListRequest(page.ToString(CultureInfo.InvariantCulture), size.ToString(CultureInfo.InvariantCulture))
        {
            Params = (parameters ?? new Dictionary<string, object?>()).ToDictionary(p => p.Key,
                p => (IReadOnlyList<string>)new[] { Parameter(p.Value) })
        };
        var resolution = QueryResolver.NamedQuery(Pipeline.Model, definition, request, rowFilter: null, values: Pipeline.Dialect.Values);
        if (!resolution.IsValid) { Fail(string.Join(" ", resolution.Errors.Select(e => e.Message))); return null!; }
        var compiled = Pipeline.Dialect.QueryCompiler.Compile(resolution.Query!);
        var total = Convert.ToInt32(scope.Connection.ExecuteScalar(compiled.Count.Sql, RecordReader.Params(compiled.Count), scope.Transaction), CultureInfo.InvariantCulture);
        var entity = Pipeline.Model.FindEntity(definition.From)!;
        var rows = new List<EntityRecord>();
        foreach (var row in RecordReader.Query(scope.Connection, compiled.Data, scope.Transaction))
        {
            var values = Pipeline.Reader.ToQueryRow(compiled, row);
            if (!values.TryGetValue("id", out var id)) { Fail("Handler data queries must select id."); return null!; }
            var rowKey = KeyValues.KeyOf(entity.Key, id!);
            var record = Pipeline.Reader.Read(scope.Connection, scope.Transaction, entity, rowKey)!;
            // An aggregate root's row carries its live children (add-handler-child-collections).
            foreach (var collection in entity.Children)
                record[collection.Name] = new ChildRecords(Pipeline.Aggregates.ChildOf(collection),
                    Pipeline.Aggregates.Read(scope.Connection, scope.Transaction, collection, rowKey));
            rows.Add(Pipeline.Calculations.ForRules(entity, record, new Dictionary<string, object?>()));
        }
        return new(rows, total);
    }

    static string Parameter(object? value) => value switch
    {
        DateTime date => date.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
        DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        RecordRef reference => reference.Key.Text,
        RecordKey key => key.Text,
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? ""
    };

    static object? Normalize(object? value) => value switch
    {
        RecordRef reference => Normalize(reference.Key),
        // An integer key stays a JSON number; any other key is its text.
        RecordKey { Types: [RecordKeyPartType.Integer] } key => (long)key.Parts[0],
        RecordKey key => key.Text,
        Karu.Extensions.Sdk.ValueRecord parts => Normalize(parts.ToDictionary()),
        IReadOnlyDictionary<string, object?> map => map.ToDictionary(pair => pair.Key, pair => Normalize(pair.Value)),
        string => value,
        // A collection of an aggregate root: a list of child value dictionaries (add-handler-child-collections).
        System.Collections.IEnumerable items => items.Cast<object?>().Select(Normalize).ToList(),
        _ => value
    };

    RecordKey CreateCore(string entity, IReadOnlyDictionary<string, object?> values)
    {
        var name = Require(entity, contract.Data?.Creates);
        var definition = Pipeline.Model.FindEntity(name);
        if (definition is null || definition.OwnerField is not null) { Fail($"'{name}' is not a root entity."); return null!; }
        var result = Pipeline.Create(Nested(), definition, JsonSerializer.SerializeToElement(Normalize(values)));
        Check(result);
        return result.Id!;
    }

    void RunCore(string command, RecordKey key, IReadOnlyDictionary<string, object?>? input = null)
    {
        var name = Require(command, contract.Data?.Commands);
        var definition = Pipeline.Model.Commands.FirstOrDefault(c => c.QualifiedName == name);
        if (definition is null || definition.Kind != CommandKind.Custom) { Fail($"'{name}' is not a custom command."); return; }
        // The pipeline parses the key again as the command entity's key type: a key from the wire is typed by guessing.
        Check(Pipeline.Run(Nested(), definition, key, JsonSerializer.SerializeToElement(Normalize(input ?? new Dictionary<string, object?>()))));
    }

    void Check(WriteOutcome result)
    {
        if (!result.IsOk) Fail(string.Join(" ", result.Errors.Select(e => e.Message).DefaultIfEmpty(result.Status.ToString())));
    }
}
