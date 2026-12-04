using Karu.Data.Dialect;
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
            if (field.Name == entity.Id.Name) throw new ArgumentException("The id is generated and cannot be supplied.", nameof(values));
            var p = "p" + parameters.Count;
            columns.Add(Quote(field.Column));
            placeholders.Add("@" + p);
            parameters[p] = value;
        }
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

        var table = TableName(entity);
        var sql = columns.Count == 0
            ? $"INSERT INTO {table} DEFAULT VALUES RETURNING {Quote(entity.Id.Column)}"
            : $"INSERT INTO {table} ({string.Join(", ", columns)}) VALUES ({string.Join(", ", placeholders)}) RETURNING {Quote(entity.Id.Column)}";
        return new CompiledSql(sql, parameters);
    }

    public CompiledSql Update(EntityDef entity, long id, IReadOnlyDictionary<string, object?> values, UpdateGuard? guard = null)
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
        parameters["id"] = id;

        var sql = $"UPDATE {TableName(entity)} SET {string.Join(", ", assignments)} " +
                  $"WHERE {Quote(entity.Id.Column)} = @id{LiveCondition(entity)}";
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

    public CompiledSql SoftDelete(EntityDef entity, long id, object deletedAtStored)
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
        parameters["id"] = id;
        var sql = $"UPDATE {TableName(entity)} SET {assignment} WHERE {Quote(entity.Id.Column)} = @id{LiveCondition(entity)}";
        return new CompiledSql(sql, parameters);
    }

    public CompiledSql HardDelete(EntityDef entity, long id) =>
        new($"DELETE FROM {TableName(entity)} WHERE {Quote(entity.Id.Column)} = @id", new Dictionary<string, object?> { ["id"] = id });

    private static string TableName(EntityDef entity) => SqlIdentifiers.Table(entity.Schema, entity.Table);

    /// <summary>The key and, for a managed entity, deletedAt are never written.</summary>
    private static bool IsGenerated(EntityDef entity, FieldDef field) =>
        field.Name == entity.Id.Name || (entity.HasDeletedAt && field.Name == entity.DeletedAt.Name);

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
