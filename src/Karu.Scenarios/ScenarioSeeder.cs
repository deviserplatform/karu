using System.Data.Common;
using System.Globalization;
using Dapper;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using Karu.Model.Scenarios;
using Karu.Model.Yaml;

namespace Karu.Scenarios;

/// <summary>Direct fixture storage in one transaction. No save pipeline, contracts or business side effects.</summary>
public sealed class ScenarioSeeder(ScenarioContext context)
{
    sealed class Row(EntityDef entity, ScenarioMap source, Row? owner)
    {
        public EntityDef Entity { get; } = entity;
        public ScenarioMap Source { get; } = source;
        public Row? Owner { get; } = owner;
        public RecordKey? Id { get; set; }
        public Dictionary<string, object?> Values { get; } = new(StringComparer.Ordinal);
        public List<Link> Links { get; } = [];
    }
    sealed record Link(FieldDef Field, ScenarioScalar Selector, Row? Target, RecordKey? StoredId);
    readonly ScenarioRecordResolver resolver = new(context.Provider, context.Model);

    public void Seed(string feature)
    {
        using var connection = context.Provider.Connections.Open();
        using var transaction = context.Provider.BeginWriteTransaction(connection, TimeSpan.FromSeconds(30));
        var rows = new List<Row>();
        foreach (var entry in context.Scenario.Given.Entries)
        {
            var entity = resolver.Entity(feature, entry.Key.Value);
            if (entity.IsChild) Fail(entry.Key, "a root fixture", "Standalone child fixtures are forbidden.");
            foreach (var item in ((ScenarioList)entry.Value).Items) Add(entity, (ScenarioMap)item, null);
        }
        foreach (var row in rows) Prepare(row);
        foreach (var row in rows)
        foreach (var field in row.Entity.DeclaredFields.Where(f => f.Type == FieldType.Ref))
        {
            if (row.Source[field.Name] is not ScenarioScalar { Kind: not ScenarioScalarKind.Null } scalar) continue;
            var target = context.Model.FindEntity(field.Target!.QualifiedName)!;
            var matches = rows.Where(r => r.Entity == target && ScenarioRecordResolver.UniqueFields(target)
                .Any(f => r.Values.TryGetValue(f.Name, out var stored) && ScenarioValues.Matches(context.Provider.Values, f, scalar, stored))
                || target.Key.Assigned && ScenarioValues.Compatible(target.Id, scalar)
                    && r.Values.TryGetValue(target.Id.Name, out var storedKey) && ScenarioValues.Matches(context.Provider.Values, target.Id, scalar, storedKey)).ToArray();
            var storedIds = resolver.Find(target, scalar, connection, transaction);
            if (matches.Length + storedIds.Count != 1)
                Fail(scalar.Source, $"exactly one live {target.QualifiedName} matching '{scalar.Text}'", $"Matched {matches.Length + storedIds.Count} distinct fixture/stored records.");
            row.Links.Add(new(field, scalar, matches.SingleOrDefault(), storedIds.Count == 1 ? storedIds[0] : null));
        }
        var pending = rows.ToList();
        while (pending.Count > 0)
        {
            var ready = pending.FirstOrDefault(r => (r.Owner == null || r.Owner.Id != null)
                && r.Links.Where(l => l.Field.Required).All(l => l.StoredId != null || l.Target!.Id != null));
            if (ready == null)
            {
                var blocked = pending[0];
                var link = blocked.Links.FirstOrDefault(l => l.Field.Required && l.Target?.Id == null);
                Fail(link?.Selector.Source ?? blocked.Source.Source, "satisfiable fixture reference dependencies", "Required fixture references form an unsatisfiable cycle.");
            }
            Insert(ready!, connection, transaction);
            pending.Remove(ready!);
        }
        foreach (var row in rows)
        {
            var patches = row.Links.Where(l => row.Values[l.Field.Name] == null).ToDictionary(l => l.Field.Name,
                l => StoredKey(l.Field, l.StoredId ?? l.Target!.Id), StringComparer.Ordinal);
            if (patches.Count == 0) continue;
            var sql = context.Provider.Writes.Update(row.Entity, row.Id!, patches);
            try { connection.Execute(sql.Sql, new DynamicParameters(sql.Parameters), transaction); }
            catch (DbException) { Fail(row.Links.First(l => patches.ContainsKey(l.Field.Name)).Selector.Source, "valid fixture references", "Fixture reference update violated a storage constraint."); }
        }
        transaction.Commit();

        void Add(EntityDef entity, ScenarioMap source, Row? owner)
        {
            var row = new Row(entity, source, owner);
            rows.Add(row);
            foreach (var entry in source.Entries)
            {
                if (entity.Child(entry.Key.Value) is { } child)
                    foreach (var value in ((ScenarioList)entry.Value).Items) Add(context.Model.FindEntity(child.Entity)!, (ScenarioMap)value, row);
                else if (entry.Key.Value == entity.Id.Name && entity.Key.Assigned) continue;
                else if (entity.Field(entry.Key.Value) is not { IsPlatform: false } field || !field.HasColumn && field.Type != FieldType.Value)
                    Fail(entry.Key, "a stored declared fixture field", "Generated and non-stored fields cannot be seeded.");
            }
        }
    }

    void Prepare(Row row)
    {
        // An assigned key is part of the fixture: the scenario chooses it, and the insert writes it.
        if (row.Entity.Key.Assigned) Store(row, row.Entity.Id, row.Entity.Id.Name, row.Source[row.Entity.Id.Name], row.Source.Source);
        foreach (var field in row.Entity.DeclaredFields)
        {
            var value = row.Source[field.Name];
            if (field.Type == FieldType.Value)
            {
                if (value is not null and not ScenarioMap and not ScenarioScalar { Kind: ScenarioScalarKind.Null })
                    Fail(value.Source, "a nested value object", "Fixture value is not an object.");
                if (value is not ScenarioMap parts)
                {
                    if (field.Required) Fail(value?.Source ?? row.Source.Source, $"required storage field {field.Name}", $"Fixture field '{field.Name}' is missing or null.");
                    foreach (var part in field.Parts) row.Values[field.StorageName(part)] = null;
                }
                else foreach (var part in field.Parts) Store(row, part, field.StorageName(part), parts[part.Name], parts.Source);
            }
            else if (field.HasColumn) Store(row, field, field.Name, value, row.Source.Source);
        }
    }

    void Store(Row row, FieldDef field, string name, ScenarioValue? value, YNode fallback)
    {
        if (field.Type == FieldType.Ref && value is ScenarioScalar { Kind: not ScenarioScalarKind.Null }) { row.Values[name] = null; return; }
        object? stored = null;
        try { stored = value == null ? field.Default == null ? null : context.Provider.Values.ToDb(field, field.Default) : ScenarioValues.Stored(context.Provider.Values, field, value); }
        catch (Exception e) when (e is FormatException or OverflowException or Karu.Data.Dialect.ValueConversionException)
        { Fail(value?.Source ?? fallback, $"a valid stored {field.Type} for {name}", "Fixture value has an invalid storage type, enum, precision or scale."); }
        if (stored == null && field.Required) Fail(value?.Source ?? fallback, $"required storage field {name}", $"Fixture field '{name}' is missing or null.");
        row.Values[name] = stored;
    }

    void Insert(Row row, DbConnection connection, DbTransaction transaction)
    {
        foreach (var link in row.Links) row.Values[link.Field.Name] = StoredKey(link.Field, link.StoredId ?? link.Target!.Id);
        if (row.Owner != null) row.Values[row.Entity.OwnerField!.Name] = StoredKey(row.Entity.OwnerField, row.Owner.Id);
        var sql = context.Provider.Writes.Insert(row.Entity, row.Values);
        try
        {
            var inserted = connection.ExecuteScalar(sql.Sql, new DynamicParameters(sql.Parameters), transaction);
            // An assigned key is the one the fixture gave; a generated one comes back from the insert.
            row.Id = KeyValues.KeyOf(row.Entity.Key, context.Provider.Values.FromDb(row.Entity.Id, row.Entity.Key.Assigned ? row.Values[row.Entity.Id.Name] : inserted)!);
        }
        catch (DbException error)
        {
            var field = context.Provider.Errors.TryMapUnique(error, row.Entity);
            Fail(field == null ? row.Source.Source : row.Source[field]?.Source ?? row.Source.Source, "a fixture satisfying storage constraints",
                field == null ? "Fixture insertion violated a storage constraint." : $"Fixture unique field '{field}' is duplicated.");
        }
    }

    /// <summary>The storage form of <paramref name="key"/> (null while the target is not inserted yet) as the value of the reference field <paramref name="field"/>.</summary>
    object? StoredKey(FieldDef field, RecordKey? key) =>
        key is null ? null : context.Provider.Values.ToDb(field, KeyValues.Raw(KeyValues.KeyTypeOf(field)!.Value, key));

    static void Fail(YNode node, string expected, string actual) => throw new ScenarioFailure(ScenarioPhase.Setup, new(ScenarioLocation.At(node), expected, actual));
}
