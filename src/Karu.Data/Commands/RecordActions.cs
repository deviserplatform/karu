using System.Globalization;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Data.Commands;

/// <summary>
/// The per-record <c>_actions</c> (design D8): for each id (an integer, or a <see cref="RecordKey"/> of any type), the actions the caller may run on that record now.
/// </summary>
public sealed class RecordActions(IDialectProvider dialect, AppModel model)
{
    /// <summary>The standard action names in <c>_actions</c>.</summary>
    public const string Update = "update", Delete = "delete";

    /// <summary>
    /// The action names for each distinct id of <paramref name="ids"/>, in this order: <c>update</c>, <c>delete</c>,
    /// then the entity's custom commands in feature declaration order. A candidate is dropped when <see cref="Access"/>
    /// refuses it; otherwise it is listed for the ids that match its <see cref="ActionConditions"/> condition (every id
    /// when it has none), with one <see cref="QueryResolver.Matching"/> query per candidate with a condition.
    /// <c>delete</c> is listed without the reference check, which runs only on the delete itself. The ids are expected
    /// to be live records; Matching never matches a soft-deleted one.
    /// </summary>
    public IReadOnlyDictionary<long, IReadOnlyList<string>> For(EntityDef entity, IReadOnlyList<long> ids, Caller caller) =>
        ForKeys(entity, [.. ids.Select(id => RecordKey.Of(id))], caller)
            .ToDictionary(kv => kv.Key.AsInt64(), kv => kv.Value);

    /// <summary>
    /// As <see cref="For(EntityDef, IReadOnlyList{long}, Caller)"/>, for the ids of records of any key type (the keys of
    /// <paramref name="entity"/>'s own key type, as read from its rows). It has a name of its own: a list of integer literals would
    /// otherwise fit both overloads.
    /// </summary>
    public IReadOnlyDictionary<RecordKey, IReadOnlyList<string>> ForKeys(EntityDef entity, IReadOnlyList<RecordKey> ids, Caller caller)
    {
        var distinct = ids.Distinct().ToList();
        var result = distinct.ToDictionary(id => id, _ => new List<string>());
        if (distinct.Count == 0) return Freeze(result);

        var candidates = new List<(string Name, ConditionDef? Condition)>();
        if (entity.Allows(StandardAction.Update) && Access.Allows(model, entity, StandardAction.Update, caller))
            candidates.Add((Update, ActionConditions.Update(model, entity)));
        if (entity.Allows(StandardAction.Delete) && Access.Allows(model, entity, StandardAction.Delete, caller))
            candidates.Add((Delete, ActionConditions.Delete(model, entity)));
        foreach (var command in model.Commands.Where(c => c.Kind == CommandKind.Custom && c.Entity == entity.QualifiedName))
            if (Access.Allows(model, command, caller))
                candidates.Add((command.Name, ActionConditions.Command(command)));

        if (candidates.Count == 0) return Freeze(result);

        using var connection = candidates.Any(c => c.Condition is not null) ? dialect.Connections.Open() : null;
        foreach (var (name, condition) in candidates)
        {
            IEnumerable<RecordKey> matched = distinct;
            if (condition is not null)
            {
                var cq = dialect.QueryCompiler.Compile(QueryResolver.MatchingKeys(model, entity, distinct, condition, dialect.Values));
                var output = cq.Select[0].OutputName;
                matched = connection!.Query(cq.Data.Sql, new DynamicParameters(cq.Data.Parameters))
                    .Select(r => KeyOf(entity, ((IDictionary<string, object?>)r)[output]))
                    .ToHashSet();
            }
            foreach (var id in matched)
                if (result.TryGetValue(id, out var list)) list.Add(name);
        }
        return Freeze(result);
    }

    /// <summary>
    /// The collections of <paramref name="entity"/> whose <c>readonlyWhen</c> holds on the live record
    /// <paramref name="id"/> now, in declaration order (add-children-and-value-objects D5, <c>_readOnly</c>). Empty for an
    /// entity without such a collection, with no query.
    /// </summary>
    public IReadOnlyList<string> ReadOnlyCollections(EntityDef entity, long id) => ReadOnlyCollections(entity, RecordKey.Of(id));

    /// <summary>As <see cref="ReadOnlyCollections(EntityDef, long)"/>, for a record of any key type.</summary>
    public IReadOnlyList<string> ReadOnlyCollections(EntityDef entity, RecordKey id)
    {
        var guarded = entity.Children.Where(c => c.ReadonlyWhen is not null).ToList();
        if (guarded.Count == 0) return [];
        var names = new List<string>();
        using var connection = dialect.Connections.Open();
        foreach (var collection in guarded)
        {
            var cq = dialect.QueryCompiler.Compile(QueryResolver.MatchingKeys(model, entity, [id], collection.ReadonlyWhen!, dialect.Values));
            var output = cq.Select[0].OutputName;
            var matched = connection.Query(cq.Data.Sql, new DynamicParameters(cq.Data.Parameters))
                .Any(r => KeyOf(entity, ((IDictionary<string, object?>)r)[output]) == id);
            if (matched) names.Add(collection.Name);
        }
        return names;
    }

    /// <summary>
    /// The <c>_readOnly</c> names of the live record <paramref name="id"/> (add-conditions-audit-row-filter D6): the
    /// fields whose <c>readonlyWhen</c> holds now in field order, then <see cref="ReadOnlyCollections"/>. Empty, with no
    /// query, for an entity that declares neither.
    /// </summary>
    public IReadOnlyList<string> ReadOnlyNames(EntityDef entity, long id) => ReadOnlyNames(entity, RecordKey.Of(id));

    /// <summary>As <see cref="ReadOnlyNames(EntityDef, long)"/>, for a record of any key type.</summary>
    public IReadOnlyList<string> ReadOnlyNames(EntityDef entity, RecordKey id)
    {
        var names = new List<string>();
        var guarded = entity.Fields.Where(f => f.ReadonlyWhen is not null).ToList();
        if (guarded.Count > 0)
        {
            using var connection = dialect.Connections.Open();
            foreach (var field in guarded)
            {
                var cq = dialect.QueryCompiler.Compile(QueryResolver.MatchingKeys(model, entity, [id], field.ReadonlyWhen!, dialect.Values));
                var output = cq.Select[0].OutputName;
                var matched = connection.Query(cq.Data.Sql, new DynamicParameters(cq.Data.Parameters))
                    .Any(r => KeyOf(entity, ((IDictionary<string, object?>)r)[output]) == id);
                if (matched) names.Add(field.Name);
            }
        }
        names.AddRange(ReadOnlyCollections(entity, id));
        return names;
    }

    private RecordKey KeyOf(EntityDef entity, object? stored) => KeyValues.KeyOf(entity.Key, dialect.Values.FromDb(entity.Id, stored)!);

    private static IReadOnlyDictionary<RecordKey, IReadOnlyList<string>> Freeze(Dictionary<RecordKey, List<string>> result) =>
        result.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<string>)kv.Value.AsReadOnly());
}
