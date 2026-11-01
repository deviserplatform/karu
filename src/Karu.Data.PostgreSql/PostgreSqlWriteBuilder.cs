using Karu.Data.Dialect;
using Karu.Metamodel;

namespace Karu.Data.PostgreSql;

/// <summary>Builds <c>INSERT ... RETURNING "id"</c>, <c>UPDATE ... WHERE "id" = @id AND "deleted_at" IS NULL</c> (optionally guarded) and the soft-delete UPDATE, with every value as a parameter; identifiers come from the metamodel.</summary>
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

        var sql = columns.Count == 0
            ? $"INSERT INTO {Quote(entity.Table)} DEFAULT VALUES RETURNING {Quote(entity.Id.Column)}"
            : $"INSERT INTO {Quote(entity.Table)} ({string.Join(", ", columns)}) VALUES ({string.Join(", ", placeholders)}) RETURNING {Quote(entity.Id.Column)}";
        return new CompiledSql(sql, parameters);
    }

    public CompiledSql Update(EntityDef entity, long id, IReadOnlyDictionary<string, object?> values, UpdateGuard? guard = null)
    {
        var assignments = new List<string>();
        var parameters = new Dictionary<string, object?>();
        foreach (var (name, value) in values)
        {
            var field = entity.Field(name) ?? throw new ArgumentException($"{entity.Name} has no field '{name}'.", nameof(values));
            if (field.Name == entity.Id.Name || field.Name == entity.DeletedAt.Name)
                throw new ArgumentException($"{entity.Name}.{field.Name} is generated and cannot be updated.", nameof(values));
            var p = "p" + parameters.Count;
            assignments.Add($"{Quote(field.Column)} = @{p}");
            parameters[p] = value;
        }
        if (assignments.Count == 0) throw new ArgumentException($"An update of {entity.Name} needs at least one field.", nameof(values));
        parameters["id"] = id;

        var sql = $"UPDATE {Quote(entity.Table)} SET {string.Join(", ", assignments)} " +
                  $"WHERE {Quote(entity.Id.Column)} = @id AND {Quote(entity.DeletedAt.Column)} IS NULL";
        if (guard is not null)
        {
            var field = entity.Field(guard.Field)
                ?? throw new ArgumentException($"{entity.Name} has no field '{guard.Field}' to guard on.", nameof(guard));
            if (field.Name == entity.Id.Name || field.Name == entity.DeletedAt.Name)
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
        ArgumentNullException.ThrowIfNull(deletedAtStored);
        var parameters = new Dictionary<string, object?> { ["p0"] = deletedAtStored, ["id"] = id };
        var sql = $"UPDATE {Quote(entity.Table)} SET {Quote(entity.DeletedAt.Column)} = @p0 " +
                  $"WHERE {Quote(entity.Id.Column)} = @id AND {Quote(entity.DeletedAt.Column)} IS NULL";
        return new CompiledSql(sql, parameters);
    }

    private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";
}
