using Dapper;
using Karu.Data.Commands;
using Karu.Data.Dialect;
using Karu.Data.Providers;
using Karu.Data.Query;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Runtime;

/// <summary>The per-record <c>_actions</c> and <c>_readOnly</c> of records whose key is of any type. An integer-keyed
/// entity goes through <see cref="RecordActions"/> unchanged; a uuid or string key runs the same candidates and
/// conditions through <see cref="QueryResolver.MatchingKeys"/>.</summary>
public sealed class RecordKeyActions
{
    private readonly RecordActions actions;
    private readonly AppModel model;
    private readonly Lazy<IDialectProvider> dialectOf;
    private IDialectProvider dialect => dialectOf.Value;

    /// <summary>The adapter of one request: the data source is looked up only when a uuid or string key needs it, so a
    /// host that registers just <see cref="RecordActions"/> serves integer keys as before.</summary>
    public RecordKeyActions(HttpContext context, AppModel model, RecordActions actions)
    {
        this.model = model;
        this.actions = actions;
        dialectOf = new(() => context.RequestServices.GetRequiredService<ActiveDataSource>().Provider);
    }

    /// <summary>The action names of each distinct key of <paramref name="keys"/>, as <see cref="RecordActions.For"/> lists them.</summary>
    public IReadOnlyDictionary<RecordKey, IReadOnlyList<string>> For(EntityDef entity, IReadOnlyList<RecordKey> keys, Caller caller)
    {
        if (entity.Key.Parts.Count == 1 && entity.Key.Type == KeyType.Int)
        {
            var byId = actions.For(entity, [.. keys.Select(k => k.AsInt64())], caller);
            return byId.ToDictionary(kv => RecordKey.Of(kv.Key), kv => kv.Value);
        }

        var distinct = keys.Distinct().ToList();
        var result = distinct.ToDictionary(k => k, _ => new List<string>());
        var candidates = new List<(string Name, ConditionDef? Condition)>();
        if (distinct.Count > 0)
        {
            if (entity.Allows(StandardAction.Update) && Access.Allows(model, entity, StandardAction.Update, caller))
                candidates.Add((RecordActions.Update, ActionConditions.Update(model, entity)));
            if (entity.Allows(StandardAction.Delete) && Access.Allows(model, entity, StandardAction.Delete, caller))
                candidates.Add((RecordActions.Delete, ActionConditions.Delete(model, entity)));
            foreach (var command in model.Commands.Where(c => c.Kind == CommandKind.Custom && c.Entity == entity.QualifiedName))
                if (Access.Allows(model, command, caller))
                    candidates.Add((command.Name, ActionConditions.Command(command)));
        }

        using var connection = candidates.Any(c => c.Condition is not null) ? dialect.Connections.Open() : null;
        foreach (var (name, condition) in candidates)
        {
            IEnumerable<RecordKey> matched = distinct;
            if (condition is not null) matched = Matching(connection!, entity, distinct, condition);
            foreach (var key in matched)
                if (result.TryGetValue(key, out var list)) list.Add(name);
        }
        return result.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<string>)kv.Value.AsReadOnly());
    }

    /// <summary>The <c>_readOnly</c> names of the live record <paramref name="key"/>: fields, then collections.</summary>
    public IReadOnlyList<string> ReadOnlyNames(EntityDef entity, RecordKey key)
    {
        if (entity.Key.Parts.Count == 1 && entity.Key.Type == KeyType.Int) return actions.ReadOnlyNames(entity, key.AsInt64());
        var guarded = entity.Fields.Where(f => f.ReadonlyWhen is not null).Select(f => (f.Name, f.ReadonlyWhen!))
            .Concat(entity.Children.Where(c => c.ReadonlyWhen is not null).Select(c => (c.Name, c.ReadonlyWhen!))).ToList();
        if (guarded.Count == 0) return [];
        using var connection = dialect.Connections.Open();
        return [.. guarded.Where(g => Matching(connection, entity, [key], g.Item2).Any()).Select(g => g.Name)];
    }

    private IEnumerable<RecordKey> Matching(System.Data.Common.DbConnection connection, EntityDef entity, IReadOnlyList<RecordKey> keys,
        ConditionDef condition)
    {
        var cq = dialect.QueryCompiler.Compile(QueryResolver.MatchingKeys(model, entity, keys, condition, dialect.Values));
        var output = cq.Select[0].OutputName;
        return connection.Query(cq.Data.Sql, new DynamicParameters(cq.Data.Parameters))
            .Select(r => KeyValues.KeyOf(entity.Key, ((IDictionary<string, object?>)r)[output]!))
            .ToList();
    }
}
