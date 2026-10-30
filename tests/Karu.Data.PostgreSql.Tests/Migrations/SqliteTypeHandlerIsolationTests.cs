using System.Text.Json;
using Dapper;
using Karu.Data.Query;
using Karu.Data.Records;
using Karu.Data.Sqlite;
using Karu.Metamodel;

namespace Karu.Data.PostgreSql.Tests.Migrations;

/// <summary>
/// Design D3: SQLite's process-wide Dapper DateTime handler must not rewrite PostgreSQL parameters, because the
/// PostgreSQL converter binds datetimes as DateTimeOffset.
/// </summary>
public class SqliteTypeHandlerIsolationTests
{
    private static readonly EntityDef Event = new("catalogue", "Event",
    [
        TestSupport.Field("name", FieldType.String),
        TestSupport.Field("happenedAt", FieldType.DateTime),
    ]);

    [PostgresFact]
    public void Postgres_insert_with_a_datetime_succeeds_after_sqlite_registered_its_type_handlers()
    {
        var sqlite = new SqliteProvider(":memory:");
        sqlite.RegisterTypeHandlers();
        sqlite.RegisterTypeHandlers(); // idempotent

        using var schema = new PgSchema();
        using (var c = schema.Open()) QueryAndWriteTests.CreateTables(schema.Provider, c, Event);
        var service = new RecordService(schema.Provider, new AppModel("backoffice", "Back office",
            [new FeatureDef("catalogue", "Catalogue", [Event], [])], new DataSourceDef("default", "postgresql", null)));

        var created = service.Create(Event, JsonDocument.Parse("""{"name":"launch","happenedAt":"2026-10-28T09:05:00+01:00"}""").RootElement);

        Assert.True(created.IsValid, string.Join("; ", created.Errors));
        var expected = new DateTime(2026, 10, 28, 8, 5, 0, DateTimeKind.Utc);
        Assert.Equal(expected, created.Record!["happenedAt"]);
        Assert.Equal(expected, Assert.Single(service.List(Event, new ListRequest()).Items)["happenedAt"]);
        using var conn = schema.Open();
        Assert.True(conn.ExecuteScalar<bool>("SELECT happened_at = '2026-10-28T08:05:00Z'::timestamptz FROM catalogue_event"));
        Assert.Equal("timestamp with time zone", conn.ExecuteScalar<string>(
            "SELECT pg_typeof(happened_at)::text FROM catalogue_event"));
    }
}
