using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Karu.Data.Records;
using Karu.Extensions;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using Karu.Model.Scenarios;

namespace Karu.Scenarios;

/// <summary>Partial positive observations in one unfiltered, live-only read snapshot.</summary>
public sealed class ScenarioExpectations(ScenarioContext context)
{
    readonly ScenarioRecordResolver resolver = new(context.Provider, context.Model);
    readonly Dictionary<string, IReadOnlyList<Dictionary<string, object?>>> cache = new(StringComparer.Ordinal);
    DbConnection connection = null!;
    DbTransaction transaction = null!;

    public IReadOnlyList<ScenarioMismatch> Check(string feature)
    {
        cache.Clear();
        using var opened = context.Provider.Connections.Open();
        using var read = context.Provider.BeginReadTransaction(opened);
        connection = opened; transaction = read;
        var problems = new List<ScenarioMismatch>();
        foreach (var entry in context.Scenario.Expect.Entries)
        {
            if (entry.Key.Value is "rejected" or "forbidden" or "errors") continue;
            if (entry.Key.Value == "count")
            {
                problems.AddRange(Counts(feature, (ScenarioMap)entry.Value));
                continue;
            }
            foreach (var expected in ((ScenarioList)entry.Value).Items.Cast<ScenarioMap>())
            {
                try
                {
                    ScenarioMismatch? problem;
                    if (entry.Key.Value == "Approval") problem = ScenarioApprovalExpectations.Check(context, feature, expected, connection, transaction);
                    else if (entry.Key.Value == "Notification") problem = ScenarioNotificationExpectations.Check(context, expected, connection, transaction);
                    else
                    {
                        var entity = resolver.Entity(feature, entry.Key.Value);
                        var rows = Rows(entity);
                        var count = rows.Count(row => Matches(entity, row, expected));
                        problem = count == 1 ? null : new(MismatchLocation(entity, rows, expected, count),
                            "exactly one live " + entity.QualifiedName + " matching " + ScenarioText.Format(expected),
                            $"Matched {count} records; candidates: " + JsonSerializer.Serialize(rows.Select(row => Projection(entity, row))));
                    }
                    if (problem != null) problems.Add(problem);
                }
                catch (ScenarioFailure failure) { problems.Add(failure.Problem); }
                catch { problems.Add(new(ScenarioLocation.At(expected.Source), "successful expectation evaluation", "Scenario expectation evaluation failed; internal details are suppressed.")); }
            }
        }
        return problems.AsReadOnly();
    }

    /// <summary>The <c>count</c> expectation (add-idempotent-commands D7): the number of live records of each entity.</summary>
    IEnumerable<ScenarioMismatch> Counts(string feature, ScenarioMap counts)
    {
        foreach (var (key, value) in counts.Entries)
        {
            var entity = resolver.Entity(feature, key.Value);
            var expected = long.Parse(((ScenarioScalar)value).Text, System.Globalization.CultureInfo.InvariantCulture);
            var actual = Rows(entity).Count;
            if (actual != expected)
                yield return new(ScenarioLocation.At(value.Source), $"{expected} live {entity.QualifiedName}",
                    $"Found {actual} live {entity.QualifiedName}.");
        }
    }

    IReadOnlyList<Dictionary<string, object?>> Rows(EntityDef entity)
    {
        if (!cache.TryGetValue(entity.QualifiedName, out var rows)) cache[entity.QualifiedName] = rows = resolver.Rows(entity, connection, transaction);
        return rows;
    }

    bool Matches(EntityDef entity, Dictionary<string, object?> row, ScenarioMap expected)
    {
        // Stored identity/field constraints run first, independent of YAML key order: an unrelated row's
        // calculation must not fail an assertion that selects another record by its ordinary fields.
        foreach (var entry in expected.Entries.Where(e => entity.Field(e.Key.Value) is { } f && (!f.IsComputed || f.Stored)))
            if (!FieldMatches(entity.Field(entry.Key.Value)!, row, entry.Value)) return false;
        foreach (var entry in expected.Entries.Where(e => entity.Child(e.Key.Value) != null))
        {
            var child = context.Model.FindEntity(entity.Child(entry.Key.Value)!.Entity)!;
            var owned = Rows(child).Where(r => Equals(r[child.OwnerField!.Name], row[entity.Id.Name])).ToArray();
            foreach (var item in ((ScenarioList)entry.Value).Items.Cast<ScenarioMap>())
                if (owned.Count(r => Matches(child, r, item)) != 1) return false;
        }
        foreach (var entry in expected.Entries.Where(e => entity.Field(e.Key.Value) is { IsComputed: true, Stored: false }))
        {
            var field = entity.Field(entry.Key.Value)!;
            if (!row.ContainsKey(field.Name)) row[field.Name] = Calculate(entity, row, field, entry.Value);
            if (!FieldMatches(field, row, entry.Value)) return false;
        }
        return true;
    }

    bool FieldMatches(FieldDef field, Dictionary<string, object?> row, ScenarioValue expected, string? path = null)
    {
        path ??= field.Name;
        if (field.Type == FieldType.Value)
        {
            if (expected is ScenarioScalar { Kind: ScenarioScalarKind.Null }) return field.Parts.All(p => row[field.StorageName(p)] == null);
            return ((ScenarioMap)expected).Entries.All(e => FieldMatches(field.Part(e.Key.Value)!, row, e.Value, field.StorageName(field.Part(e.Key.Value)!)));
        }
        var actual = row.GetValueOrDefault(path);
        if (field.Type == FieldType.Ref)
        {
            if (expected is ScenarioScalar { Kind: ScenarioScalarKind.Null }) return actual == null;
            var id = resolver.Resolve(context.Model.FindEntity(field.Target!.QualifiedName)!, (ScenarioScalar)expected, connection, transaction, ScenarioPhase.Expectation);
            return actual != null && RefKey(field, actual) == id;
        }
        return ScenarioValues.Matches(context.Provider.Values, field, expected, actual);
    }

    /// <summary>The key a stored reference value holds, as its target's key type.</summary>
    RecordKey RefKey(FieldDef field, object stored) => KeyValues.KeyOf(field.Target!.KeyType, context.Provider.Values.FromDb(field, stored)!);

    ScenarioLocation MismatchLocation(EntityDef entity, IReadOnlyList<Dictionary<string, object?>> rows, ScenarioMap expected, int count)
    {
        if (count != 0) return ScenarioLocation.At(expected.Source);
        var anchors = expected.Entries.Where(e => entity.Field(e.Key.Value) is { Unique: true, HasColumn: true }).ToArray();
        var candidates = anchors.Length == 0 ? rows : rows.Where(r => anchors.All(e => FieldMatches(entity.Field(e.Key.Value)!, r, e.Value))).ToArray();
        if (candidates.Count != 1) return ScenarioLocation.At(expected.Source);
        var row = candidates[0];
        foreach (var entry in expected.Entries)
        {
            if (entity.Field(entry.Key.Value) is { } field && !FieldMatches(field, row, entry.Value)) return ScenarioLocation.At(entry.Value.Source);
            if (entity.Child(entry.Key.Value) is { } collection)
            {
                var child = context.Model.FindEntity(collection.Entity)!;
                var owned = Rows(child).Where(r => Equals(r[child.OwnerField!.Name], row[entity.Id.Name])).ToArray();
                foreach (var item in ((ScenarioList)entry.Value).Items.Cast<ScenarioMap>())
                    if (owned.Count(r => Matches(child, r, item)) != 1) return ScenarioLocation.At(item.Source);
            }
        }
        return ScenarioLocation.At(expected.Source);
    }

    object? Calculate(EntityDef entity, Dictionary<string, object?> row, FieldDef field, ScenarioValue at)
    {
        try
        {
            var values = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var input in entity.Fields.Where(f => !f.IsComputed && f != (entity.HasDeletedAt ? entity.DeletedAt : null) && f != entity.OwnerField))
            {
                if (input.Type == FieldType.Value)
                {
                    var parts = input.Parts.ToDictionary(p => p.Name, p => context.Provider.Values.FromDb(p, row[input.StorageName(p)]), StringComparer.Ordinal);
                    values[input.Name] = parts.Values.All(v => v == null) ? null : parts;
                }
                else if (input.Type == FieldType.Ref && row[input.Name] is { } stored)
                {
                    var id = RefKey(input, stored);
                    var target = context.Model.FindEntity(input.Target!.QualifiedName)!;
                    var referenced = Rows(target).SingleOrDefault(r => Equals(r[target.Id.Name], row[input.Name]));
                    var display = referenced == null ? id.Text
                        : Convert.ToString(context.Provider.Values.FromDb(target.DisplayField, referenced[target.DisplayField.Name]), CultureInfo.InvariantCulture) ?? id.Text;
                    values[input.Name] = new RecordRef(id, display);
                }
                else values[input.Name] = context.Provider.Values.FromDb(input, row.GetValueOrDefault(input.Name));
            }
            var inputRecord = EntityRecord.Create(SchemaMap.Entity(entity), values, forCalculation: true);
            var result = context.Invoker.InvokeAsync(field.Computed!, inputRecord.ToJson()).GetAwaiter().GetResult();
            if (result.Failure != null || result.Value == null) throw new InvalidOperationException();
            var value = WireFormat.Read(SchemaMap.Kind(field.Type), result.Value.Value);
            var checkField = new FieldDef(field.Name, field.Type, field.Column, field.Label, min: field.Min, max: field.Max,
                enumValues: field.EnumValues, precision: field.Precision, scale: field.Scale, target: field.Target);
            var checkedValue = FieldRules.ValidateFields([checkField], JsonSerializer.SerializeToElement(new Dictionary<string, object?> { [field.Name] = value }), entity.Name);
            if (!checkedValue.IsValid) throw new InvalidOperationException();
            return context.Provider.Values.ToDb(field, checkedValue.Values[field.Name]);
        }
        catch { throw new ScenarioFailure(ScenarioPhase.Expectation, new(ScenarioLocation.At(at.Source), "a valid calculated value for " + field.Name, "Non-stored calculation failed; internal details are suppressed.")); }
    }

    Dictionary<string, object?> Projection(EntityDef entity, Dictionary<string, object?> row)
    {
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var field in entity.DeclaredFields)
        {
            if (field.Type == FieldType.Value)
            {
                var parts = field.Parts.ToDictionary(p => p.Name, p => context.Provider.Values.FromDb(p, row[field.StorageName(p)]), StringComparer.Ordinal);
                result[field.Name] = parts.Values.All(v => v == null) ? null : parts;
            }
            else if (field.Type == FieldType.Ref && row[field.Name] is { } storedRef)
            {
                var target = context.Model.FindEntity(field.Target!.QualifiedName)!;
                var referenced = Rows(target).SingleOrDefault(r => Equals(r[target.Id.Name], storedRef));
                result[field.Name] = referenced == null ? "<missing live reference>" : ScenarioRecordResolver.UniqueFields(target)
                    .ToDictionary(f => f.Name, f => context.Provider.Values.FromDb(f, referenced[f.Name]), StringComparer.Ordinal);
            }
            else if (row.TryGetValue(field.Name, out var stored)) result[field.Name] = context.Provider.Values.FromDb(field, stored);
        }
        foreach (var collection in entity.Children)
        {
            var child = context.Model.FindEntity(collection.Entity)!;
            result[collection.Name] = Rows(child).Where(r => Equals(r[child.OwnerField!.Name], row[entity.Id.Name])).Select(r => Projection(child, r)).ToArray();
        }
        return result;
    }
}

internal static class ScenarioText
{
    public static string Format(ScenarioValue value) => value switch
    {
        ScenarioScalar { Kind: ScenarioScalarKind.String } s => JsonSerializer.Serialize(s.Text),
        ScenarioScalar { Kind: ScenarioScalarKind.Null } => "null",
        ScenarioScalar { Kind: ScenarioScalarKind.Boolean } s => s.Text.ToLowerInvariant(),
        ScenarioScalar s => s.Text,
        ScenarioMap map => "{ " + string.Join(", ", map.Entries.Select(e => e.Key.Value + ": " + Format(e.Value))) + " }",
        ScenarioList list => "[" + string.Join(", ", list.Items.Select(Format)) + "]",
        _ => "<unsupported value>"
    };
}
