using Karu.Data.Dialect;
using Karu.Metamodel;

namespace Karu.Data.PostgreSql;

/// <summary>Builds <c>INSERT ... RETURNING "id"</c> and <c>UPDATE ... WHERE "id" = @id AND "deleted_at" IS NULL</c> with every value as a parameter; identifiers come from the metamodel.</summary>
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

    public CompiledSql Update(EntityDef entity, long id, IReadOnlyDictionary<string, object?> values)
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
        return new CompiledSql(sql, parameters);
    }

    private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";
}
