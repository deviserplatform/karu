using Karu.Data.Dialect;
using Karu.Metamodel;

namespace Karu.Data.PostgreSql;

/// <summary>Builds <c>INSERT ... RETURNING "id"</c> with every value as a parameter; identifiers come from the metamodel.</summary>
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

    private static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";
}
