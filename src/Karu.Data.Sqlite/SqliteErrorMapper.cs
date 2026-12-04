using System.Data.Common;
using Karu.Data.Dialect;
using Karu.Metamodel;
using Microsoft.Data.Sqlite;

namespace Karu.Data.Sqlite;

/// <summary>Maps SQLite's "UNIQUE constraint failed: table.column" error to the field that owns the column.</summary>
public sealed class SqliteErrorMapper : IDbErrorMapper
{
    private const int SqliteConstraint = 19; // primary result code; extended codes are not always reported
    private const int ForeignKeyExtendedCode = 787; // SQLITE_CONSTRAINT_FOREIGNKEY
    private const string Prefix = "UNIQUE constraint failed:";

    public string? TryMapUnique(DbException exception, EntityDef entity)
    {
        if (exception is not SqliteException e || e.SqliteErrorCode != SqliteConstraint) return null;
        var at = e.Message.IndexOf(Prefix, StringComparison.Ordinal);
        if (at < 0) return null;
        foreach (var part in e.Message[(at + Prefix.Length)..].Split(','))
        {
            var qualified = part.Trim().TrimEnd('.').TrimEnd('\'');
            var dot = qualified.IndexOf('.');
            if (dot < 0 || qualified[..dot] != entity.Table) continue;
            var column = qualified[(dot + 1)..];
            var field = entity.Fields.FirstOrDefault(f => f.Column == column);
            if (field is not null) return field.Name;
        }
        return null;
    }

    public bool TryMapForeignKey(DbException exception) =>
        exception is SqliteException e && e.SqliteErrorCode == SqliteConstraint && e.SqliteExtendedErrorCode == ForeignKeyExtendedCode;
}
