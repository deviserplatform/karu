using Karu.Data.Dialect;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Data.PostgreSql;

/// <summary>Builds <c>INSERT ... RETURNING "id"</c>, <c>UPDATE ... WHERE "id" = @id AND &lt;live condition&gt;</c> (optionally guarded), the soft-delete UPDATE and the hard DELETE, with every value as a parameter; identifiers come from the metamodel (design D8: a mapped entity's table is schema-qualified and its live condition follows its soft-delete strategy).</summary>
public sealed class PostgreSqlWriteBuilder : IWriteBuilder
{
    public CompiledSql Insert(EntityDef entity, IReadOnlyDictionary<string, object?> values)
    {
        var columns = new List<string>();
        var placeholders = new List<string>();
        var parameters = new Dictionary<string, object?>();
        foreach (var (name, value) in values)
        {
            var field = entity.Field(name) ?? throw new ArgumentException($"{entity.Name} has no field '{name}'.", nameof(values));
            if (!entity.Key.Assigned && field.Name == entity.Id.Name) throw new ArgumentException("The id is generated and cannot be supplied.", nameof(values));
            var p = "p" + parameters.Count;
            columns.Add(Quote(field.Column));
            placeholders.Add("@" + p);
            parameters[p] = value;
        }
        if (entity.Key.Assigned)
        {
            // An assigned key is written like any column (add-record-keys D6); it must have been given.
            // A composite key is always assigned: every part is a named column and must have been given (add-composite-keys D4).
            if (entity.Key.Parts.Any(part => !values.ContainsKey(part.Name))) throw new NotSupportedException($"{entity.Name} does not generate its key, so Karu cannot insert it.");
        }
        else
        {
            switch (entity.Storage.KeyGeneration)
            {
                case KeyGeneration.Identity or KeyGeneration.Default:
                    break;
                case KeyGeneration.Sequence:
                    if (entity.Storage.Sequence is not { } sequence) throw new InvalidOperationException($"{entity.Name} generates its key from a sequence but names none.");
                    columns.Insert(0, Quote(entity.Id.Column));
                    placeholders.Insert(0, "nextval(CAST(@seq AS regclass))");
                    parameters["seq"] = sequence;
                    break;
                case KeyGeneration.None:
                    throw new NotSupportedException($"{entity.Name} does not generate its key, so Karu cannot insert it.");
                default:
                    throw new NotSupportedException(entity.Storage.KeyGeneration.ToString());
            }
        }

        var table = TableName(entity);
        var sql = columns.Count == 0
            ? $"INSERT INTO {table} DEFAULT VALUES RETURNING {Quote(entity.Key.Parts[0].Column)}"
            : $"INSERT INTO {table} ({string.Join(", ", columns)}) VALUES ({string.Join(", ", placeholders)}) RETURNING {Quote(entity.Key.Parts[0].Column)}";
        return new CompiledSql(sql, parameters);
    }

    public CompiledSql Update(EntityDef entity, RecordKey id, IReadOnlyDictionary<string, object?> values, UpdateGuard? guard = null)
    {
        var assignments = new List<string>();
        var parameters = new Dictionary<string, object?>();
        foreach (var (name, value) in values)
        {
            var field = entity.Field(name) ?? throw new ArgumentException($"{entity.Name} has no field '{name}'.", nameof(values));
            if (IsGenerated(entity, field))
                throw new ArgumentException($"{entity.Name}.{field.Name} is generated and cannot be updated.", nameof(values));
            var p = "p" + parameters.Count;
            assignments.Add($"{Quote(field.Column)} = @{p}");
            parameters[p] = value;
        }
        if (assignments.Count == 0) throw new ArgumentException($"An update of {entity.Name} needs at least one field.", nameof(values));
        var where = KeyCondition(entity, id, parameters);

        var sql = $"UPDATE {TableName(entity)} SET {string.Join(", ", assignments)} " +
                  $"WHERE {where}{LiveCondition(entity)}";
        if (guard is not null)
        {
            var field = entity.Field(guard.Field)
                ?? throw new ArgumentException($"{entity.Name} has no field '{guard.Field}' to guard on.", nameof(guard));
            if (IsGenerated(entity, field))
                throw new ArgumentException($"{entity.Name}.{field.Name} cannot be a guard.", nameof(guard));
            if (guard.Values.Count == 0) throw new ArgumentException("A guard needs at least one value.", nameof(guard));
            var placeholders = new List<string>();
            foreach (var value in guard.Values)
            {
                var g = "g" + placeholders.Count;
                placeholders.Add("@" + g);
                parameters[g] = value;
            }
            sql += $" AND {Quote(field.Column)} IN ({string.Join(", ", placeholders)})";
        }
        return new CompiledSql(sql, parameters);
    }

    public CompiledSql SoftDelete(EntityDef entity, RecordKey id, object deletedAtStored)
    {
        var soft = entity.SoftDelete;
        var parameters = new Dictionary<string, object?>();
        string assignment;
        switch (soft.Kind)
        {
            case SoftDeleteKind.Platform:
                ArgumentNullException.ThrowIfNull(deletedAtStored);
                parameters["p0"] = deletedAtStored;
                assignment = $"{Quote(entity.DeletedAt.Column)} = @p0";
                break;
            case SoftDeleteKind.Timestamp:
                ArgumentNullException.ThrowIfNull(deletedAtStored);
                parameters["p0"] = deletedAtStored;
                assignment = $"{Quote(soft.Column!)} = @p0";
                break;
            case SoftDeleteKind.Flag:
                // The flag is set, not bound: deletedAtStored does not apply.
                assignment = $"{Quote(soft.Column!)} = TRUE";
                break;
            case SoftDeleteKind.None:
                throw new InvalidOperationException($"{entity.Name} has no soft delete.");
            default:
                throw new NotSupportedException(soft.Kind.ToString());
        }
        var where = KeyCondition(entity, id, parameters);
        var sql = $"UPDATE {TableName(entity)} SET {assignment} WHERE {where}{LiveCondition(entity)}";
        return new CompiledSql(sql, parameters);
    }

    public CompiledSql HardDelete(EntityDef entity, RecordKey id)
    {
        var parameters = new Dictionary<string, object?>();
        return new($"DELETE FROM {TableName(entity)} WHERE {KeyCondition(entity, id, parameters)}", parameters);
    }

    public CompiledSql KeyExists(EntityDef entity, RecordKey id)
    {
        var parameters = new Dictionary<string, object?>();
        return new($"SELECT 1 FROM {TableName(entity)} WHERE {KeyCondition(entity, id, parameters)}", parameters);
    }

    /// <summary>The key condition: <c>"col" = @id</c> for a single-part key (unchanged), else one <c>"col" = @idN</c> per part,
    /// <c>AND</c>-joined in key order, each bound to its part's storage form (add-composite-keys D4). Adds the parameters.</summary>
    private static string KeyCondition(EntityDef entity, RecordKey id, Dictionary<string, object?> parameters)
    {
        var key = entity.Key;
        if (key.Parts.Count == 1)
        {
            parameters["id"] = KeyParameter(entity, id);
            return $"{Quote(key.Parts[0].Column)} = @id";
        }
        var raw = KeyValues.RawParts(key, id);
        var terms = new List<string>();
        for (var i = 0; i < raw.Count; i++)
        {
            var name = "id" + i;
            parameters[name] = PartParameter(key.PartTypes[i], raw[i]);
            terms.Add($"{Quote(key.Parts[i].Column)} = @{name}");
        }
        return string.Join(" AND ", terms);
    }

    /// <summary>The key as its column binds it (<see cref="KeyValues.Raw(KeyDef, RecordKey)"/>: a long for an integer key, else the canonical text, bound as a <see cref="Guid"/> for a uuid column).</summary>
    private static object KeyParameter(EntityDef entity, RecordKey id) => KeyValues.Raw(entity.Key, id) is string text && entity.Key.Type == KeyType.Uuid ? Guid.Parse(text) : KeyValues.Raw(entity.Key, id);

    private static object PartParameter(KeyType type, object raw) => type == KeyType.Uuid && raw is string text ? Guid.Parse(text) : raw;

    private static string TableName(EntityDef entity) => SqlIdentifiers.Table(entity.Schema, entity.Table);

    /// <summary>The key and, for a managed entity, deletedAt are never written.</summary>
    private static bool IsGenerated(EntityDef entity, FieldDef field) =>
        entity.Key.Parts.Any(part => part.Name == field.Name) || (entity.HasDeletedAt && field.Name == entity.DeletedAt.Name);

    /// <summary>The live condition, with its leading <c> AND </c>; empty when the entity has no soft delete (design D1 item 1).</summary>
    private static string LiveCondition(EntityDef entity)
    {
        var soft = entity.SoftDelete;
        return soft.Kind switch
        {
            SoftDeleteKind.Platform => $" AND {Quote(entity.DeletedAt.Column)} IS NULL",
            SoftDeleteKind.Timestamp => $" AND {Quote(soft.Column!)} IS NULL",
            SoftDeleteKind.Flag => $" AND {Quote(soft.Column!)} IS NOT TRUE",
            SoftDeleteKind.None => "",
            _ => throw new NotSupportedException(soft.Kind.ToString()),
        };
    }

    private static string Quote(string identifier) => SqlIdentifiers.Quote(identifier);
}
