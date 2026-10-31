using System.Data;
using Dapper;

namespace Karu.DataAccess;

public enum AuditAction { Create, Update, Delete, Transition }

/// <summary>A typed platform model persisted by Dapper (not a YAML entity).</summary>
public sealed class AuditEntry
{
    public long Id { get; set; }
    public DateTime At { get; set; }
    public string UserName { get; set; } = "";
    public string Entity { get; set; } = "";
    public long EntityId { get; set; }
    public AuditAction Action { get; set; }
    public string? Changes { get; set; }
    public Guid CorrelationId { get; set; }
    public bool Success { get; set; }
}

public static class AuditStore
{
    public const string CreateTableSql = """
        CREATE TABLE IF NOT EXISTS audit_entries (
          id             INTEGER PRIMARY KEY,
          at             TEXT    NOT NULL,
          user_name      TEXT    NOT NULL,
          entity         TEXT    NOT NULL,
          entity_id      INTEGER NOT NULL,
          action         TEXT    NOT NULL,
          changes        TEXT    NULL,
          correlation_id TEXT    NOT NULL,
          success        INTEGER NOT NULL
        );
        """;

    public static long Insert(IDbConnection conn, AuditEntry e) =>
        conn.ExecuteScalar<long>("""
            INSERT INTO audit_entries (at, user_name, entity, entity_id, action, changes, correlation_id, success)
            VALUES (@At, @UserName, @Entity, @EntityId, @Action, @Changes, @CorrelationId, @Success)
            RETURNING id;
            """,
            new
            {
                At = e.At.ToUniversalTime().ToString(SqliteValueConverter.DateTimeFormat, System.Globalization.CultureInfo.InvariantCulture),
                e.UserName, e.Entity, e.EntityId,
                Action = e.Action.ToString(),
                e.Changes,
                CorrelationId = e.CorrelationId.ToString("D"),
                e.Success,
            });

    public static IReadOnlyList<AuditEntry> ForEntity(IDbConnection conn, string entity, long entityId) =>
        conn.Query<AuditEntry>("""
            SELECT id AS Id, at AS At, user_name AS UserName, entity AS Entity, entity_id AS EntityId,
                   action AS Action, changes AS Changes, correlation_id AS CorrelationId, success AS Success
            FROM audit_entries WHERE entity = @entity AND entity_id = @entityId ORDER BY id
            """, new { entity, entityId }).ToList();
}

/// <summary>Dapper type handlers needed so typed platform models round-trip on SQLite (see FINDINGS).</summary>
public static class DapperSqliteSetup
{
    private static int _done;

    public static void Register()
    {
        if (Interlocked.Exchange(ref _done, 1) == 1) return;
        SqlMapper.AddTypeHandler(new GuidTextHandler());
        SqlMapper.AddTypeHandler(new UtcDateTimeHandler());
    }

    private sealed class GuidTextHandler : SqlMapper.TypeHandler<Guid>
    {
        public override void SetValue(IDbDataParameter p, Guid value) { p.DbType = DbType.String; p.Value = value.ToString("D"); }
        public override Guid Parse(object value) => value is string s ? Guid.Parse(s) : (Guid)value;
    }

    private sealed class UtcDateTimeHandler : SqlMapper.TypeHandler<DateTime>
    {
        public override void SetValue(IDbDataParameter p, DateTime value)
        {
            p.DbType = DbType.String;
            p.Value = value.ToUniversalTime().ToString(SqliteValueConverter.DateTimeFormat, System.Globalization.CultureInfo.InvariantCulture);
        }
        public override DateTime Parse(object value) =>
            (DateTime)SqliteValueConverter.FromDb(FieldType.DateTime, value, "DateTime")!;
    }
}
