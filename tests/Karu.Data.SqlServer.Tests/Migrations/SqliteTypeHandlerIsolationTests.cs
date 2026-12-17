using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Schema;
using Karu.Data.Sqlite;
using Karu.Metamodel;

namespace Karu.Data.SqlServer.Tests.Migrations;

/// <summary>
/// Design D7: SQLite's process-wide Dapper type handlers (<c>Guid</c> as text, <c>DateTime</c> as UTC text) must not rewrite SQL
/// Server parameters. The converter binds datetimes as <see cref="DateTimeOffset"/> and uuids as <see cref="Guid"/>; this test
/// registers the handlers and round-trips both, and reads the type the server received, which says whether a plain
/// <see cref="Guid"/> value is enough or a <c>DbParameter</c> with <c>DbType.Guid</c> would be needed.
/// </summary>
public class SqliteTypeHandlerIsolationTests
{
    private static readonly KeyDef UuidKey =
        new([FieldDef.ForDeclaredId(KeyType.Uuid, true, null)], KeySource.Declared, KeyType.Uuid, true, KeyGeneration.None, null);

    private static readonly EntityDef Event = new("catalogue", "Event",
    [
        new FieldDef("name", FieldType.String, "name", Label.ForField("catalogue", "Event", "name"), required: true, max: 100),
        TestSupport.Field("happenedAt", FieldType.DateTime),
    ], key: UuidKey);

    private static readonly Guid Key = Guid.Parse("0b0f3a64-7e0c-4f6e-9a3d-2f6f1f0f6a11");

    [DbFact]
    public void SqlServer_insert_with_a_datetime_and_a_uuid_key_succeeds_after_sqlite_registered_its_type_handlers()
    {
        var sqlite = new SqliteProvider(":memory:");
        sqlite.RegisterTypeHandlers();
        sqlite.RegisterTypeHandlers(); // idempotent

        using var db = new TestDb();
        var values = db.Provider.Values;
        using var c = db.Open();
        TestSupport.Exec(c, string.Join("\n", SchemaOperation.ForNewEntity(Event).Select(db.Provider.Ddl.Render)));

        var row = new Dictionary<string, object?>
        {
            ["id"] = values.ToDb(Event.Id, Key.ToString()),
            ["name"] = "launch",
            ["happened_at"] = values.ToDb(Event.Field("happenedAt")!, "2026-10-28T09:05:00+01:00"),
        };
        Assert.IsType<Guid>(row["id"]);
        Assert.IsType<DateTimeOffset>(row["happened_at"]);
        c.Execute("INSERT INTO catalogue_event (id, name, happened_at) VALUES (@id, @name, @happened_at)", new DynamicParameters(row));

        // What the server received for the uuid and the datetime.
        var parameters = new DynamicParameters(row);
        Assert.Equal("uniqueidentifier", c.ExecuteScalar<string>("SELECT CONVERT(varchar(40), SQL_VARIANT_PROPERTY(@id, 'BaseType'))", parameters));
        Assert.Equal("datetimeoffset", c.ExecuteScalar<string>("SELECT CONVERT(varchar(40), SQL_VARIANT_PROPERTY(@happened_at, 'BaseType'))", parameters));

        var stored = (IDictionary<string, object>)c.QuerySingle<dynamic>("SELECT * FROM catalogue_event WHERE id = @id", new DynamicParameters(row));
        var expected = new DateTime(2026, 10, 28, 8, 5, 0, DateTimeKind.Utc);
        Assert.Equal(expected, values.FromDb(Event.Field("happenedAt")!, stored["happened_at"]));
        Assert.Equal(Key.ToString(), values.FromDb(Event.Id, stored["id"]));
        Assert.True(c.ExecuteScalar<bool>("SELECT CASE WHEN happened_at = '2026-10-28T08:05:00Z' THEN 1 ELSE 0 END FROM catalogue_event"));
        Assert.Equal("datetimeoffset", c.ExecuteScalar<string>("SELECT TYPE_NAME(system_type_id) FROM sys.columns WHERE object_id = OBJECT_ID('catalogue_event') AND name = 'happened_at'"));
        Assert.Equal("uniqueidentifier", c.ExecuteScalar<string>("SELECT TYPE_NAME(system_type_id) FROM sys.columns WHERE object_id = OBJECT_ID('catalogue_event') AND name = 'id'"));
    }
}
