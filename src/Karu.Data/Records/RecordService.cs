using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Metamodel;

namespace Karu.Data.Records;

/// <summary>
/// List, read, create and update records, run named queries and lookups for any entity of <paramref name="model"/>:
/// resolver → compiler → Dapper → value conversion (design §8, D4).
/// </summary>
public sealed class RecordService(IDialectProvider dialect, AppModel model)
{
    public ListResult List(EntityDef entity, ListRequest request)
    {
        var resolution = QueryResolver.ListQuery(model, entity, request);
        if (!resolution.IsValid)
            return new ListResult([], 0, resolution.Page, resolution.Size, Errors(resolution));

        var (rows, total, compiled) = Run(resolution.Query!);
        var items = rows.Select(r => ToRecord(entity, compiled, r)).ToList();
        return new ListResult(items, total, resolution.Page, resolution.Size, []);
    }

    /// <summary>A named query (named-queries spec): rows keyed by path, a reference as <see cref="RefValue"/>.</summary>
    public QueryResult Query(QueryDef query, ListRequest request)
    {
        var resolution = QueryResolver.NamedQuery(model, query, request, dialect.Values);
        if (!resolution.IsValid)
            return new QueryResult([], 0, resolution.Page, resolution.Size, Errors(resolution));

        var (rows, total, compiled) = Run(resolution.Query!);
        var items = rows.Select(r => ToQueryRow(compiled, r)).ToList();
        return new QueryResult(items, total, resolution.Page, resolution.Size, []);
    }

    /// <summary>Live records of <paramref name="entity"/> for a picker (entity-references spec, Lookup endpoint).</summary>
    public LookupResult Lookup(EntityDef entity, string? q, string? size)
    {
        var resolution = QueryResolver.Lookup(entity, q, size);
        if (!resolution.IsValid) return new LookupResult([], 0, Errors(resolution));

        var (rows, total, compiled) = Run(resolution.Query!);
        var items = new List<RefValue>();
        foreach (var row in rows)
        {
            long id = 0;
            string? display = null;
            foreach (var (field, stored) in compiled.Values(row))
            {
                if (field.DisplayOf is null) id = (long)dialect.Values.FromDb(field.Field, stored)!;
                else display = Text(dialect.Values.FromDb(field.Field, stored));
            }
            items.Add(new RefValue(id, display ?? Text(id)!));
        }
        return new LookupResult(items, total, []);
    }

    public CreateResult Create(EntityDef entity, JsonElement body)
    {
        var validation = FieldRules.Validate(entity, body);
        var errors = validation.Errors.ToList();

        using var connection = dialect.Connections.Open();
        using var tx = connection.BeginTransaction();

        // Reference checks run inside the insert transaction and join the other field errors (design D4).
        CheckReferences(connection, tx, entity, validation, errors);
        if (errors.Count > 0)
        {
            tx.Rollback();
            return new CreateResult(null, InFieldOrder(entity, errors));
        }

        var stored = Stored(entity, validation);
        var insert = dialect.Writes.Insert(entity, stored);
        long newId;
        try
        {
            newId = Convert.ToInt64(connection.ExecuteScalar(insert.Sql, Params(insert), tx), CultureInfo.InvariantCulture);
            tx.Commit();
        }
        catch (DbException ex) when (dialect.Errors.TryMapUnique(ex, entity) is { } fieldName)
        {
            tx.Rollback();
            return new CreateResult(null, [Unique(entity, fieldName)]);
        }

        var record = Get(connection, entity, newId) ?? throw new InvalidOperationException($"Created {entity.Name} {newId} could not be read back.");
        return new CreateResult(record, []);
    }

    /// <summary>The live record <paramref name="id"/> of <paramref name="entity"/>, or null when it is missing or soft-deleted.</summary>
    public Record? Get(EntityDef entity, long id)
    {
        using var connection = dialect.Connections.Open();
        return Get(connection, entity, id);
    }

    /// <summary>
    /// Replace every declared field of the live record <paramref name="id"/> with the create rules: a field left out is
    /// null, and <c>required</c> still applies (design D6). Validation, the live check, reference checks, the write and
    /// the unique mapping share one transaction; nothing is written unless the result is valid.
    /// </summary>
    public UpdateResult Update(EntityDef entity, long id, JsonElement body)
    {
        var validation = FieldRules.Validate(entity, body);
        var errors = validation.Errors.ToList();

        using var connection = dialect.Connections.Open();
        using var tx = connection.BeginTransaction();

        var live = dialect.QueryCompiler.Compile(QueryResolver.Exists(entity, id)).Count;
        if (Convert.ToInt64(connection.ExecuteScalar(live.Sql, Params(live), tx), CultureInfo.InvariantCulture) == 0)
        {
            tx.Rollback();
            return UpdateResult.Missing;
        }

        CheckReferences(connection, tx, entity, validation, errors);
        if (errors.Count > 0)
        {
            tx.Rollback();
            return new UpdateResult(null, InFieldOrder(entity, errors), false);
        }

        var update = dialect.Writes.Update(entity, id, Stored(entity, validation));
        try
        {
            if (connection.Execute(update.Sql, Params(update), tx) == 0)
            {
                tx.Rollback();
                return UpdateResult.Missing;
            }
            tx.Commit();
        }
        catch (DbException ex) when (dialect.Errors.TryMapUnique(ex, entity) is { } fieldName)
        {
            tx.Rollback();
            return new UpdateResult(null, [Unique(entity, fieldName)], false);
        }

        var record = Get(connection, entity, id) ?? throw new InvalidOperationException($"Updated {entity.Name} {id} could not be read back.");
        return new UpdateResult(record, [], false);
    }

    /// <summary>A <c>reference</c> error for each reference value whose target has no live record.</summary>
    private void CheckReferences(DbConnection connection, DbTransaction tx, EntityDef entity, ValidationResult validation, List<FieldError> errors)
    {
        foreach (var field in entity.Fields.Where(f => f.Type == FieldType.Ref))
        {
            if (!validation.Values.TryGetValue(field.Name, out var value) || value is not long id) continue;
            var target = Target(field);
            var exists = dialect.QueryCompiler.Compile(QueryResolver.Exists(target, id)).Count;
            if (Convert.ToInt64(connection.ExecuteScalar(exists.Sql, Params(exists), tx), CultureInfo.InvariantCulture) == 0)
                errors.Add(new FieldError(field.Name, "reference", $"{target.Label.Text} {Text(id)} does not exist."));
        }
    }

    private Dictionary<string, object?> Stored(EntityDef entity, ValidationResult validation) =>
        validation.Values.ToDictionary(kv => kv.Key, kv => dialect.Values.ToDb(entity.Field(kv.Key)!, kv.Value));

    private static FieldError Unique(EntityDef entity, string fieldName)
    {
        var label = entity.Field(fieldName)?.Label.Text ?? fieldName;
        return new FieldError(fieldName, "unique", $"{label} is already used.");
    }

    private EntityDef Target(FieldDef reference) =>
        model.FindEntity(reference.Target!.QualifiedName)
        ?? throw new InvalidOperationException($"Unknown entity '{reference.Target.QualifiedName}'.");

    /// <summary>Errors sorted by the entity's field order (stable); errors on no field or an unknown field go last.</summary>
    private static List<FieldError> InFieldOrder(EntityDef entity, List<FieldError> errors)
    {
        var rank = entity.Fields.Select((f, i) => (f.Name, i)).ToDictionary(x => x.Name, x => x.i, StringComparer.Ordinal);
        return errors.Select((e, i) => (e, i))
            .OrderBy(x => x.e.Field is { } f && rank.TryGetValue(f, out var r) ? r : int.MaxValue)
            .ThenBy(x => x.i)
            .Select(x => x.e).ToList();
    }

    private Record? Get(DbConnection connection, EntityDef entity, long id)
    {
        var compiled = dialect.QueryCompiler.Compile(QueryResolver.ById(model, entity, id));
        var row = Query(connection, compiled.Data, null).FirstOrDefault();
        return row is null ? null : ToRecord(entity, compiled, row);
    }

    private (List<IDictionary<string, object?>> Rows, int Total, CompiledQuery Compiled) Run(ResolvedQuery query)
    {
        var compiled = dialect.QueryCompiler.Compile(query);
        using var connection = dialect.Connections.Open();
        var rows = Query(connection, compiled.Data, null);
        var total = Convert.ToInt32(connection.ExecuteScalar(compiled.Count.Sql, Params(compiled.Count)), CultureInfo.InvariantCulture);
        return (rows, total, compiled);
    }

    private static List<FieldError> Errors(QueryResolution resolution) =>
        resolution.Errors.Select(e => new FieldError(e.Parameter, e.Code, e.Message)).ToList();

    private static List<IDictionary<string, object?>> Query(DbConnection connection, CompiledSql sql, DbTransaction? tx) =>
        connection.Query(sql.Sql, Params(sql), tx)
            .Cast<IDictionary<string, object>>()
            .Select(r => (IDictionary<string, object?>)r.ToDictionary(kv => kv.Key, kv => (object?)kv.Value))
            .ToList();

    private Record ToRecord(EntityDef entity, CompiledQuery compiled, IDictionary<string, object?> row)
    {
        var values = Typed(compiled, row);
        var record = new Record();
        foreach (var f in entity.Fields)
            record[f.Name] = values.TryGetValue(f.Name, out var v) ? v.Value : null;
        return record;
    }

    private QueryRow ToQueryRow(CompiledQuery compiled, IDictionary<string, object?> row)
    {
        var result = new QueryRow();
        foreach (var (path, (field, value)) in Typed(compiled, row)) result.Set(path, field, value);
        return result;
    }

    /// <summary>
    /// Typed values keyed by path in select order. A reference becomes a <see cref="RefValue"/> whose display is the
    /// column with <see cref="ResolvedField.DisplayOf"/> equal to its path, or its id as text when there is none
    /// (the target displays its id) or that value is null; an unset reference is null.
    /// </summary>
    private Dictionary<string, (FieldDef Field, object? Value)> Typed(CompiledQuery compiled, IDictionary<string, object?> row)
    {
        var cells = compiled.Values(row).ToList();
        var displays = cells.Where(c => c.Field.DisplayOf is not null)
            .ToDictionary(c => c.Field.DisplayOf!, c => Text(dialect.Values.FromDb(c.Field.Field, c.Stored)), StringComparer.Ordinal);
        var result = new Dictionary<string, (FieldDef, object?)>(StringComparer.Ordinal);
        foreach (var (field, stored) in cells.Where(c => c.Field.DisplayOf is null))
        {
            var value = dialect.Values.FromDb(field.Field, stored);
            if (field.Field.Type == FieldType.Ref && value is long id)
                value = new RefValue(id, displays.TryGetValue(field.Path, out var d) && d is not null ? d : Text(id)!);
            result[field.Path] = (field.Field, value);
        }
        return result;
    }

    private static string? Text(object? value) => value is null ? null : Convert.ToString(value, CultureInfo.InvariantCulture);

    private static DynamicParameters Params(CompiledSql sql) => new(sql.Parameters);
}
