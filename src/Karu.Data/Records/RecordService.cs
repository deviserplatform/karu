using System.Data.Common;
using System.Text.Json;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Metamodel;

namespace Karu.Data.Records;

/// <summary>List and create records of any entity: resolver → compiler → Dapper → value conversion (design §8).</summary>
public sealed class RecordService(IDialectProvider dialect)
{
    public ListResult List(EntityDef entity, ListRequest request)
    {
        var resolution = QueryResolver.ListQuery(entity, request);
        if (!resolution.IsValid)
            return new ListResult([], 0, resolution.Page, resolution.Size,
                resolution.Errors.Select(e => new FieldError(e.Parameter, e.Code, e.Message)).ToList());

        var compiled = dialect.QueryCompiler.Compile(resolution.Query!);
        using var connection = dialect.Connections.Open();
        var rows = Query(connection, compiled.Data, null);
        var total = Convert.ToInt32(connection.ExecuteScalar(compiled.Count.Sql, Params(compiled.Count)));
        var items = rows.Select(r => ToRecord(entity, compiled, r)).ToList();
        return new ListResult(items, total, resolution.Page, resolution.Size, []);
    }

    public CreateResult Create(EntityDef entity, JsonElement body)
    {
        var validation = FieldRules.Validate(entity, body);
        if (!validation.IsValid) return new CreateResult(null, validation.Errors);

        var stored = validation.Values.ToDictionary(
            kv => kv.Key, kv => dialect.Values.ToDb(entity.Field(kv.Key)!, kv.Value));
        var insert = dialect.Writes.Insert(entity, stored);

        using var connection = dialect.Connections.Open();
        using var tx = connection.BeginTransaction();
        long id;
        try
        {
            id = System.Convert.ToInt64(connection.ExecuteScalar(insert.Sql, Params(insert), tx));
            tx.Commit();
        }
        catch (DbException ex) when (dialect.Errors.TryMapUnique(ex, entity) is { } fieldName)
        {
            tx.Rollback();
            var label = entity.Field(fieldName)?.Label.Text ?? fieldName;
            return new CreateResult(null, [new FieldError(fieldName, "unique", $"{label} is already used.")]);
        }

        var record = Get(connection, entity, id) ?? throw new InvalidOperationException($"Created {entity.Name} {id} could not be read back.");
        return new CreateResult(record, []);
    }

    private Record? Get(DbConnection connection, EntityDef entity, long id)
    {
        var compiled = dialect.QueryCompiler.Compile(QueryResolver.ById(entity, id));
        var row = Query(connection, compiled.Data, null).FirstOrDefault();
        return row is null ? null : ToRecord(entity, compiled, row);
    }

    private static List<IDictionary<string, object?>> Query(DbConnection connection, CompiledSql sql, DbTransaction? tx) =>
        connection.Query(sql.Sql, Params(sql), tx)
            .Cast<IDictionary<string, object>>()
            .Select(r => (IDictionary<string, object?>)r.ToDictionary(kv => kv.Key, kv => (object?)kv.Value))
            .ToList();

    private Record ToRecord(EntityDef entity, CompiledQuery compiled, IDictionary<string, object?> row)
    {
        var stored = compiled.Values(row).Where(v => v.Field.DisplayOf is null)
            .ToDictionary(v => v.Field.Path, v => v.Stored, StringComparer.Ordinal);
        var record = new Record();
        foreach (var f in entity.Fields)
            record[f.Name] = dialect.Values.FromDb(f, stored.TryGetValue(f.Name, out var v) ? v : null);
        return record;
    }

    private static DynamicParameters Params(CompiledSql sql) => new(sql.Parameters);
}
