using System.Data.Common;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using Karu.Model.Scenarios;

namespace Karu.Scenarios;

/// <summary>Unfiltered, live-only platform observation; selectors never fall back to generated ids.</summary>
public sealed class ScenarioRecordResolver(IDialectProvider provider, AppModel model)
{
    public EntityDef Entity(string feature, string name) => model.FindEntity(name.Contains('.') ? name : $"{Naming.PascalCase(feature)}.{name}")
        ?? throw new InvalidOperationException("The validated scenario entity is missing.");

    public static IReadOnlyList<FieldDef> UniqueFields(EntityDef entity) => entity.DeclaredFields
        .Where(f => f.Unique && f.HasColumn && f.Type is not (FieldType.Ref or FieldType.Value)).ToArray();

    public IReadOnlyList<Dictionary<string, object?>> Rows(EntityDef entity, DbConnection connection, DbTransaction? transaction = null)
    {
        var fields = entity.Fields.SelectMany(f => f.Type == FieldType.Value
            ? f.Parts.Select(p => (Path: f.StorageName(p), Field: p))
            : f.HasColumn ? [(Path: f.Name, Field: f)] : Array.Empty<(string Path, FieldDef Field)>()).ToArray();
        var select = fields.Select((f, i) => new ResolvedField(f.Path, "t0", f.Field.Column, f.Field, "c" + i)).ToArray();
        var query = new ResolvedQuery(entity.Table, "t0", select, [], LiveCondition.For(entity, "t0"), [new(select[0], false)], null, null, entity.Schema);
        var sql = provider.QueryCompiler.Compile(query).Data;
        return connection.Query(sql.Sql, new DynamicParameters(sql.Parameters), transaction).Cast<IDictionary<string, object>>()
            .Select(row => select.ToDictionary(f => f.Path, f => row[f.OutputName] is DBNull ? null : (object?)row[f.OutputName], StringComparer.Ordinal)).ToArray();
    }

    /// <summary>The key of a row of <see cref="Rows"/>, as the entity's own key type.</summary>
    public RecordKey Key(EntityDef entity, IReadOnlyDictionary<string, object?> row) =>
        KeyValues.KeyOf(entity.Key, provider.Values.FromDb(entity.Id, row[entity.Id.Name])!);

    public IReadOnlyList<RecordKey> Find(EntityDef entity, ScenarioScalar selector, DbConnection connection, DbTransaction? transaction = null)
    {
        var fields = UniqueFields(entity);
        if (selector.Kind == ScenarioScalarKind.Null) return [];
        // A selector may also name the key: of a mapped entity with no unique field (a fresh scenario database numbers keys from 1)
        // and of an entity with an assigned key, the text of which the scenario chooses.
        RecordKey? wanted = null;
        if ((fields.Count == 0 && entity.IsMapped) || (entity.Key.Assigned && ScenarioValues.Compatible(entity.Id, selector)))
            RecordKey.TryParse(selector.Text, KeyValues.PartType(entity.Key.Type), out wanted);
        if (fields.Count == 0 && wanted == null) return [];
        return Rows(entity, connection, transaction)
            .Where(row => fields.Any(f => ScenarioValues.Matches(provider.Values, f, selector, row[f.Name])) || (wanted != null && Key(entity, row) == wanted))
            .Select(row => Key(entity, row)).Distinct().ToArray();
    }

    public RecordKey Resolve(EntityDef entity, ScenarioScalar selector, DbConnection connection, DbTransaction? transaction = null,
        ScenarioPhase phase = ScenarioPhase.Action)
    {
        var found = Find(entity, selector, connection, transaction);
        if (found.Count == 1) return found[0];
        throw new ScenarioFailure(phase, new(ScenarioLocation.At(selector.Source), $"exactly one live {entity.QualifiedName} matching '{selector.Text}'",
            UniqueFields(entity).Count == 0 && !entity.Key.Assigned ? "The entity has no stored scalar unique field." : $"Matched {found.Count} distinct live records."));
    }
}
