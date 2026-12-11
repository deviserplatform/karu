using System.Collections.Concurrent;
using System.Data.Common;
using Dapper;
using Karu.Data.Dialect;
using Karu.Metamodel;
using Npgsql;

namespace Karu.Data.PostgreSql;

/// <summary>Maps a unique violation (SQLSTATE 23505) on index <c>ux_&lt;table&gt;_&lt;column&gt;</c> to the field that owns the column, and,
/// for an entity with an assigned key, a violation of its primary key to the <c>id</c> field (add-record-keys D6: a concurrent insert of the
/// same key).</summary>
/// <param name="connections">Opens the connection of the catalog lookup that tells whether a constraint named differently from
/// <c>&lt;table&gt;_pkey</c> (a legacy primary key) is the primary key of the key column; the lookup runs once per constraint, after the
/// failed statement, on a connection of its own. Null skips it.</param>
public sealed class PostgreSqlErrorMapper(IConnectionFactory? connections = null) : IDbErrorMapper
{
    private readonly ConcurrentDictionary<(string Schema, string Table, string Constraint, string Column), bool> _primaryKeys = new();

    public string? TryMapUnique(DbException exception, EntityDef entity)
    {
        if (exception is not PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } e) return null;
        if (e.TableName is { } table && table != entity.Table) return null;
        var prefix = $"ux_{entity.Table}_";
        if (e.ConstraintName is { } index && index.StartsWith(prefix, StringComparison.Ordinal))
        {
            var column = index[prefix.Length..];
            return entity.Fields.FirstOrDefault(f => f.Column == column)?.Name;
        }
        return entity.Key.Assigned && IsPrimaryKey(e, entity) ? entity.Id.Name : null;
    }

    /// <summary>True when the violation is of the entity's primary key: the default constraint name <c>&lt;table&gt;_pkey</c> (what the
    /// managed DDL creates), else, for a legacy table whose constraint has another name, the catalog says that the constraint is the primary
    /// key of the key column (the error's own detail is redacted by the driver unless the connection string asks for it).</summary>
    private bool IsPrimaryKey(PostgresException e, EntityDef entity)
    {
        if (e.ConstraintName is not { } name) return false;
        if (string.Equals(name, entity.Table + "_pkey", StringComparison.Ordinal)) return true;
        if (connections is null || e.SchemaName is not { } schema || e.TableName is not { } table) return false;
        return _primaryKeys.GetOrAdd((schema, table, name, entity.Id.Column), key => IsPrimaryKeyOf(key.Schema, key.Table, key.Constraint, key.Column));
    }

    private bool IsPrimaryKeyOf(string schema, string table, string constraint, string column)
    {
        try
        {
            using var connection = connections!.Open();
            var columns = connection.Query<string>(
                "SELECT a.attname FROM pg_constraint c " +
                "JOIN pg_class t ON t.oid = c.conrelid JOIN pg_namespace n ON n.oid = t.relnamespace " +
                "JOIN pg_attribute a ON a.attrelid = c.conrelid AND a.attnum = ANY (c.conkey) " +
                "WHERE c.contype = 'p' AND c.conname = @constraint AND t.relname = @table AND n.nspname = @schema",
                new { constraint, table, schema }).ToList();
            return columns.Count == 1 && columns[0] == column;
        }
        catch (DbException)
        {
            return false;
        }
    }

    public bool TryMapForeignKey(DbException exception) =>
        exception is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation };
}
