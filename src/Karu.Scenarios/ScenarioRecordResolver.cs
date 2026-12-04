using System.Data.Common;
using System.Globalization;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Query;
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

    public IReadOnlyList<long> Find(EntityDef entity, ScenarioScalar selector, DbConnection connection, DbTransaction? transaction = null)
    {
        var fields = UniqueFields(entity);
        if (selector.Kind == ScenarioScalarKind.Null) return [];
        // A mapped entity with no unique field is picked by its key: a fresh scenario database numbers keys from 1.
        if (fields.Count == 0)
            return entity.IsMapped && long.TryParse(selector.Text, NumberStyles.None, CultureInfo.InvariantCulture, out var key)
                ? Rows(entity, connection, transaction).Select(row => Convert.ToInt64(row[entity.Id.Name], CultureInfo.InvariantCulture)).Where(id => id == key).Distinct().ToArray()
                : [];
        return Rows(entity, connection, transaction).Where(row => fields.Any(f => ScenarioValues.Matches(provider.Values, f, selector, row[f.Name])))
            .Select(row => Convert.ToInt64(row[entity.Id.Name], CultureInfo.InvariantCulture)).Distinct().ToArray();
    }

    public long Resolve(EntityDef entity, ScenarioScalar selector, DbConnection connection, DbTransaction? transaction = null,
        ScenarioPhase phase = ScenarioPhase.Action)
    {
        var found = Find(entity, selector, connection, transaction);
        if (found.Count == 1) return found[0];
        throw new ScenarioFailure(phase, new(ScenarioLocation.At(selector.Source), $"exactly one live {entity.QualifiedName} matching '{selector.Text}'",
            UniqueFields(entity).Count == 0 ? "The entity has no stored scalar unique field." : $"Matched {found.Count} distinct live records."));
    }
}
