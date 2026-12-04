using System.Data.Common;
using Karu.Data.Dialect;
using Karu.Metamodel;
using Npgsql;

namespace Karu.Data.PostgreSql;

/// <summary>Maps a unique violation (SQLSTATE 23505) on index <c>ux_&lt;table&gt;_&lt;column&gt;</c> to the field that owns the column.</summary>
public sealed class PostgreSqlErrorMapper : IDbErrorMapper
{
    public string? TryMapUnique(DbException exception, EntityDef entity)
    {
        if (exception is not PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } e) return null;
        if (e.TableName is { } table && table != entity.Table) return null;
        var prefix = $"ux_{entity.Table}_";
        if (e.ConstraintName is not { } index || !index.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var column = index[prefix.Length..];
        return entity.Fields.FirstOrDefault(f => f.Column == column)?.Name;
    }

    public bool TryMapForeignKey(DbException exception) =>
        exception is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation };
}
