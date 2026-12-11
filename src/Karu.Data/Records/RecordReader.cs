using System.Data.Common;
using System.Globalization;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Data.Records;

/// <summary>
/// Row reading shared by the read paths of <see cref="RecordService"/> and the write cores of
/// <see cref="SavePipeline"/>: compiled rows to typed records, references as <see cref="RefValue"/>s. Nothing is
/// calculated here.
/// </summary>
internal sealed class RecordReader(IDialectProvider dialect, AppModel model)
{
    /// <summary>The live record <paramref name="id"/> as stored, read in <paramref name="tx"/> when given: computed
    /// fields that are not stored are null (nothing is calculated); references are <see cref="RefValue"/>s.</summary>
    public Record? Read(DbConnection connection, DbTransaction? tx, EntityDef entity, RecordKey id)
    {
        var compiled = dialect.QueryCompiler.Compile(QueryResolver.ByKey(model, entity, id, null, dialect.Values));
        var row = Query(connection, compiled.Data, tx).FirstOrDefault();
        return row is null ? null : ToRecord(entity, compiled, row);
    }

    /// <summary>The display text of the live record <paramref name="id"/>, read in <paramref name="tx"/>; its id when the
    /// entity displays its id or the value is null.</summary>
    public string Display(DbConnection connection, DbTransaction tx, EntityDef entity, RecordKey id)
    {
        var compiled = dialect.QueryCompiler.Compile(QueryResolver.ByKey(model, entity, id, null, dialect.Values));
        var row = Query(connection, compiled.Data, tx).FirstOrDefault();
        var value = row is null ? null : ToRecord(entity, compiled, row)[entity.DisplayField.Name];
        return Text(value is RefValue r ? r.Display : value) ?? id.Text;
    }

    public static List<IDictionary<string, object?>> Query(DbConnection connection, CompiledSql sql, DbTransaction? tx) =>
        connection.Query(sql.Sql, Params(sql), tx)
            .Cast<IDictionary<string, object>>()
            .Select(r => (IDictionary<string, object?>)r.ToDictionary(kv => kv.Key, kv => (object?)kv.Value))
            .ToList();

    public Record ToRecord(EntityDef entity, CompiledQuery compiled, IDictionary<string, object?> row)
    {
        var values = Typed(compiled, row);
        var record = new Record();
        foreach (var f in entity.Fields)
        {
            if (f.Type == FieldType.Value)
            {
                var parts = new List<KeyValuePair<FieldDef, object?>>();
                foreach (var part in f.Parts)
                    parts.Add(new(part, values.TryGetValue(f.StorageName(part), out var partValue) ? partValue.Value : null));
                record[f.Name] = parts.All(p => p.Value is null) ? null : new ValueRecord(parts.Select(p => new KeyValuePair<string, object?>(p.Key.Name, p.Value)));
            }
            else record[f.Name] = values.TryGetValue(f.Name, out var v) ? v.Value : null;
        }
        return record;
    }

    public QueryRow ToQueryRow(CompiledQuery compiled, IDictionary<string, object?> row)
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
            if (field.Field.Type == FieldType.Ref && value is not null)
            {
                var id = KeyValues.KeyOf(field.Field.Target!.KeyType, value);
                value = new RefValue(id, displays.TryGetValue(field.Path, out var d) && d is not null ? d : id.Text);
            }
            result[field.Path] = (field.Field, value);
        }
        return result;
    }

    public static string? Text(object? value) => value is null ? null : Convert.ToString(value, CultureInfo.InvariantCulture);

    public static DynamicParameters Params(CompiledSql sql) => new(sql.Parameters);
}
