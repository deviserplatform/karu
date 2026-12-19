using System.Data;
using System.Data.Common;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Data.Records;
using Karu.Metamodel;
using static Karu.Data.SqlServer.Tests.TestSupport;

namespace Karu.Data.SqlServer.Tests;

/// <summary>Task 5.3 (design D8): the SQL Server value converter over existing tables: <c>byte</c>, fixed-length text, UTC wall time
/// in <c>datetime2</c>/<c>datetime</c>/<c>smalldatetime</c>, <c>money</c>. The values are checked without a server, then written
/// through <c>RecordService</c> and read back with a plain query.</summary>
public class MappedValueTestsSqlServer
{
    private static readonly SqlServerValueConverter Conv = new();

    private static FieldDef Mapped(string name, FieldType type, string column, string? physical = null, ReferenceTarget? target = null) =>
        new(name, type, column, new Label(name, name), physicalType: physical, mapped: true, target: target);

    /// <summary>A mapped table with one column per no-zone time type, and a timestamp soft delete of <c>datetime2(3)</c>.</summary>
    private static readonly EntityDef Event = new("legacy", "Event",
        [
            ExistingDbModels.F("Event", "d2", FieldType.DateTime, "d2", physical: "datetime2(3)"),
            ExistingDbModels.F("Event", "d", FieldType.DateTime, "d", physical: "datetime"),
            ExistingDbModels.F("Event", "sd", FieldType.DateTime, "sd", physical: "smalldatetime"),
            ExistingDbModels.F("Event", "label", FieldType.String, "label", max: 20),
        ],
        storage: ExistingDbModels.Storage(new SoftDeleteDef(SoftDeleteKind.Timestamp, "CancelledAt", "datetime2(3)")),
        table: "events", id: FieldDef.ForMappedId("event_id"));

    private static RecordService EventService(TestDb db)
    {
        using (var c = db.Open())
            foreach (var operation in Karu.Data.Schema.SchemaOperation.ForNewEntity(Event)) Exec(c, db.Provider.Ddl.Render(operation));
        return new RecordService(db.Provider, ExistingDbModels.Model(Event));
    }

    private static long NewEvent(RecordService service, object body)
    {
        var created = service.Create(Event, ExistingDbModels.Body(body));
        Assert.True(created.IsValid, ExistingDbModels.Errors(created.Errors));
        return Convert.ToInt64(created.Record!["id"], System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The raw column, read with a plain query: a wall time, as the driver returns it.</summary>
    private static object? Raw(DbConnection c, string sql)
    {
        using var command = c.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    // ---- without a server ------------------------------------------------------------------------------------------

    [Fact]
    public void A_byte_reads_as_an_integer_id_reference_and_int()
    {
        var id = FieldDef.ForMappedId("code", "tinyint");
        var reference = Mapped("category", FieldType.Ref, "code", "tinyint", new ReferenceTarget("Sales.Category", "Categories", null, "code", true));
        var count = Mapped("qty", FieldType.Int, "qty", "tinyint");
        Assert.Equal(200L, Assert.IsType<long>(Conv.FromDb(id, (byte)200)));
        Assert.Equal(200L, Assert.IsType<long>(Conv.FromDb(reference, (byte)200)));
        Assert.Equal(200, Assert.IsType<int>(Conv.FromDb(count, (byte)200)));
    }

    [Fact]
    public void Fixed_length_text_is_trimmed_and_other_text_is_not()
    {
        var nchar = Mapped("code", FieldType.String, "code", "nchar(4)");
        var chars = Mapped("code", FieldType.String, "code", "char(8)");
        var varchar = Mapped("code", FieldType.String, "code", "varchar(8)");
        Assert.Equal("ab", Conv.FromDb(nchar, "ab  "));
        Assert.Equal("ALFKI", Conv.FromDb(chars, "ALFKI   "));
        Assert.Equal("ab  ", Conv.FromDb(varchar, "ab  "));
        var key = FieldDef.ForMappedId("CustomerCode", "char(8)", KeyType.String);
        Assert.Equal("ALFKI", Conv.FromDb(key, "ALFKI   "));
    }

    [Fact]
    public void No_zone_columns_bind_unspecified_utc_wall_time_as_their_own_type()
    {
        var local = new DateTimeOffset(2026, 5, 6, 8, 30, 15, 250, TimeSpan.FromHours(2));
        var wall = new DateTime(2026, 5, 6, 6, 30, 15, 250, DateTimeKind.Unspecified);
        foreach (var (physical, dbType) in new[]
                 {
                     ("datetime2", DbType.DateTime2), ("datetime2(3)", DbType.DateTime2), ("DATETIME2 (7)", DbType.DateTime2),
                     ("datetime", DbType.DateTime), ("smalldatetime", DbType.DateTime),
                 })
        {
            var field = Mapped("at", FieldType.DateTime, "at", physical);
            var bound = Assert.IsType<SqlServerDateTimeParameter>(Conv.ToDb(field, local));
            Assert.Equal(wall, bound.Value);
            Assert.Equal(DateTimeKind.Unspecified, bound.Value.Kind);
            Assert.Equal(dbType, bound.DbType);
            Assert.Equal(bound, Assert.IsType<SqlServerDateTimeParameter>(Conv.ToQueryParameter(field, local)));
            Assert.Equal(bound, Conv.ToDb(field, "2026-05-06T08:30:15.250+02:00"));
        }
        foreach (var physical in new string?[] { null, "datetimeoffset(3)", "date" })
            Assert.Equal(local.ToUniversalTime(), Assert.IsType<DateTimeOffset>(Conv.ToDb(Mapped("at", FieldType.DateTime, "at", physical), local)));
        Assert.True(SqlServerValueConverter.IsNoZone(" datetime2(3) "));
        Assert.False(SqlServerValueConverter.IsNoZone("datetimeoffset(3)"));
        Assert.False(SqlServerValueConverter.IsNoZone(null));
    }

    [Fact]
    public void A_bound_no_zone_value_reads_back_as_the_same_utc_time()
    {
        // The audit trail passes the value ToDb produced back through FromDb; it must equal what the column read gives.
        var local = new DateTimeOffset(2026, 5, 6, 8, 30, 15, 250, TimeSpan.FromHours(2));
        var wall = new DateTime(2026, 5, 6, 6, 30, 15, 250, DateTimeKind.Unspecified);
        foreach (var physical in new[] { "datetime2(3)", "datetime", "smalldatetime" })
        {
            var field = Mapped("at", FieldType.DateTime, "at", physical);
            Assert.Equal(Conv.FromDb(field, wall), Conv.FromDb(field, Conv.ToDb(field, local)));
        }
    }

    [SqlServerFact]
    public void The_parameter_adds_a_command_parameter_of_its_type()
    {
        using var db = new TestDb();
        using var c = db.Open();
        using var command = c.CreateCommand();
        var wall = new DateTime(2026, 5, 6, 6, 30, 15, 250);
        new SqlServerDateTimeParameter(wall, DbType.DateTime2).AddParameter(command, "@p0");
        new SqlServerDateTimeParameter(wall, DbType.DateTime).AddParameter(command, "@p1");
        Assert.Equal(DbType.DateTime2, command.Parameters["@p0"].DbType);
        Assert.Equal(DbType.DateTime, command.Parameters["@p1"].DbType);
        Assert.Equal(wall, command.Parameters["@p0"].Value);
        Assert.Equal("2026-05-06 06:30:15.25 (DateTime2)", new SqlServerDateTimeParameter(wall, DbType.DateTime2).ToString());
    }

    [Fact]
    public void An_unspecified_time_reads_as_utc_only_in_a_no_zone_column()
    {
        var wall = new DateTime(2026, 5, 6, 6, 30, 15, DateTimeKind.Unspecified);
        var d2 = Mapped("at", FieldType.DateTime, "at", "datetime2(3)");
        var read = Assert.IsType<DateTime>(Conv.FromDb(d2, wall));
        Assert.Equal(DateTimeKind.Utc, read.Kind);
        Assert.Equal(wall.Ticks, read.Ticks);
        Assert.Throws<ValueConversionException>(() => Conv.FromDb(Mapped("at", FieldType.DateTime, "at"), wall));
        Assert.Throws<ValueConversionException>(() => Conv.FromDb(Mapped("at", FieldType.DateTime, "at", "datetimeoffset(3)"), wall));
    }

    [Fact]
    public void Soft_delete_values_follow_the_declared_type()
    {
        var now = new DateTime(2026, 1, 2, 3, 4, 5, 123, DateTimeKind.Utc);
        EntityDef Soft(string? physical) => new("legacy", "T", [Mapped("x", FieldType.String, "x")],
            storage: ExistingDbModels.Storage(new SoftDeleteDef(SoftDeleteKind.Timestamp, "C", physical)), table: "t", id: FieldDef.ForMappedId("t_id"));
        var d2 = Assert.IsType<SqlServerDateTimeParameter>(Conv.ToSoftDeleteDb(Soft("datetime2(3)"), now));
        Assert.Equal((DbType.DateTime2, DateTimeKind.Unspecified, now.Ticks), (d2.DbType, d2.Value.Kind, d2.Value.Ticks));
        Assert.Equal(DbType.DateTime, Assert.IsType<SqlServerDateTimeParameter>(Conv.ToSoftDeleteDb(Soft("smalldatetime"), now)).DbType);
        Assert.Equal(new DateTimeOffset(now), Assert.IsType<DateTimeOffset>(Conv.ToSoftDeleteDb(Soft(null), now)));
        Assert.Equal(new DateTimeOffset(now), Assert.IsType<DateTimeOffset>(Conv.ToSoftDeleteDb(Soft("datetimeoffset(3)"), now)));
        // A local time is converted to UTC first.
        Assert.Equal(now, Assert.IsType<SqlServerDateTimeParameter>(Conv.ToSoftDeleteDb(Soft("datetime2"), now.ToLocalTime())).Value);
    }

    [Fact]
    public void Money_keeps_the_scale_of_its_field()
    {
        var money = ExistingDbModels.F("T", "price", FieldType.Decimal, "price", physical: "money", precision: 19, scale: 4);
        var small = ExistingDbModels.F("T", "small", FieldType.Decimal, "small", physical: "smallmoney", precision: 10, scale: 4);
        Assert.Equal("12.3456", ((decimal)Conv.FromDb(money, 12.3456m)!).ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("12.3000", ((decimal)Conv.FromDb(small, 12.3m)!).ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(12.3456m, Conv.ToDb(money, "12.3456"));
        Assert.Throws<ValueConversionException>(() => Conv.ToDb(money, "12.34567"));
    }

    // ---- through a server --------------------------------------------------------------------------------------------

    [SqlServerFact]
    public void Utc_round_trip_on_datetime2_whatever_the_offset_written()
    {
        using var db = new TestDb();
        var service = EventService(db);
        var plus = NewEvent(service, new { d2 = "2026-05-06T08:30:15.250+01:00", label = "plus" });
        var minus = NewEvent(service, new { d2 = "2026-05-06T02:30:15.250-05:00", label = "minus" });
        using var c = db.Open();
        var expected = new DateTime(2026, 5, 6, 7, 30, 15, 250, DateTimeKind.Unspecified);
        // The raw columns, read with a plain query, hold the UTC wall time: a shift by any zone would fail here.
        Assert.Equal(expected, Raw(c, $"SELECT d2 FROM events WHERE event_id = {plus}"));
        Assert.Equal(expected, Raw(c, $"SELECT d2 FROM events WHERE event_id = {minus}"));
        foreach (var id in new[] { plus, minus })
        {
            var read = Assert.IsType<DateTime>(service.Get(Event, id)!["d2"]);
            Assert.Equal(DateTimeKind.Utc, read.Kind);
            Assert.Equal(DateTime.SpecifyKind(expected, DateTimeKind.Utc), read);
        }
        // The same value written again by an update.
        Assert.True(service.Update(Event, plus, ExistingDbModels.Body(new { d2 = "2026-05-07T00:00:00+02:00", label = "plus" })).IsValid);
        Assert.Equal(new DateTime(2026, 5, 6, 22, 0, 0), Raw(c, $"SELECT d2 FROM events WHERE event_id = {plus}"));
    }

    [SqlServerFact]
    public void Datetime_keeps_its_own_precision_and_smalldatetime_is_utc()
    {
        using var db = new TestDb();
        var service = EventService(db);
        var id = NewEvent(service, new { d = "2026-05-06T08:30:15.123+02:00", sd = "2026-05-06T08:30:00+02:00", label = "x" });
        using var c = db.Open();
        // datetime has a 3.33 ms step: .123 stays .123, not the .12 or .13 a datetime2(2) conversion would give.
        Assert.Equal(new DateTime(2026, 5, 6, 6, 30, 15, 123), Raw(c, $"SELECT d FROM events WHERE event_id = {id}"));
        Assert.Equal(new DateTime(2026, 5, 6, 6, 30, 0), Raw(c, $"SELECT sd FROM events WHERE event_id = {id}"));
        var record = service.Get(Event, id)!;
        Assert.Equal(new DateTime(2026, 5, 6, 6, 30, 15, 123, DateTimeKind.Utc), record["d"]);
        Assert.Equal(new DateTime(2026, 5, 6, 6, 30, 0, DateTimeKind.Utc), record["sd"]);
    }

    [SqlServerFact]
    public void Filter_on_a_datetime2_column_binds_a_datetime2_parameter()
    {
        using var db = new TestDb();
        var service = EventService(db);
        NewEvent(service, new { d2 = "2026-05-06T05:00:00Z", label = "early" });
        var late = NewEvent(service, new { d2 = "2026-05-06T09:00:00+01:00", label = "late" });
        var query = new QueryDef("EventList", "legacy", Event.QualifiedName, ["id", "d2", "label"], null, [new OrderDef("id")]);
        var request = new ListRequest { Filters = ["d2:ge:2026-05-06T07:00:00Z"], AllowedFilters = ["d2"] };

        var resolved = QueryResolver.NamedQuery(ExistingDbModels.Model(Event), query, request, db.Provider.Values);
        Assert.True(resolved.IsValid, string.Join("; ", resolved.Errors.Select(e => e.Message)));
        var compiled = db.Provider.QueryCompiler.Compile(resolved.Query!);
        var parameter = Assert.Single(compiled.Data.Parameters.Values.OfType<SqlServerDateTimeParameter>());
        Assert.Equal(DbType.DateTime2, parameter.DbType);
        Assert.Equal(new DateTime(2026, 5, 6, 7, 0, 0), parameter.Value);

        var result = service.Query(query, request);
        Assert.True(result.IsValid, string.Join("; ", result.Errors.Select(e => $"{e.Field}:{e.Code}")));
        Assert.Equal([late], result.Items.Select(r => Convert.ToInt64(r["id"], System.Globalization.CultureInfo.InvariantCulture)));
    }

    [SqlServerFact]
    public void Timestamp_soft_delete_writes_utc_wall_time()
    {
        using var db = new TestDb();
        var service = EventService(db);
        var id = NewEvent(service, new { label = "x" });
        var before = DateTime.UtcNow.AddSeconds(-2);
        Assert.True(service.Delete(Event, id).IsDeleted);
        using var c = db.Open();
        var stamp = Assert.IsType<DateTime>(Raw(c, $"SELECT CancelledAt FROM events WHERE event_id = {id}"));
        Assert.InRange(stamp, before, DateTime.UtcNow.AddSeconds(2));
        Assert.Null(service.Get(Event, id));
        Assert.Equal(DeleteStatus.Missing, service.Delete(Event, id).Status);
    }

    [SqlServerFact]
    public void Money_and_smallmoney_keep_four_digits_and_byte_and_nchar_read_back()
    {
        using var db = ExistingDbModels.ExtrasDb();
        var service = new RecordService(db.Provider, ExistingDbModels.Model(ExistingDbModels.StockHard));
        var created = service.Create(ExistingDbModels.StockHard,
            ExistingDbModels.Body(new { code = "ab", qty = 200, price = "12.3456", smallPrice = "12.3456", at = "2026-05-06T08:30:15.250+02:00" }));
        Assert.True(created.IsValid, ExistingDbModels.Errors(created.Errors));
        var id = Convert.ToInt64(created.Record!["id"], System.Globalization.CultureInfo.InvariantCulture);
        using var c = db.Open();

        // The raw columns, read with a plain query.
        Assert.Equal(12.3456m, Raw(c, "SELECT price FROM stock"));
        Assert.Equal(12.3456m, Raw(c, "SELECT small_price FROM stock"));
        Assert.Equal((byte)200, Raw(c, "SELECT qty FROM stock"));
        Assert.Equal("ab  ", Raw(c, "SELECT code FROM stock"));
        Assert.Equal(new DateTimeOffset(2026, 5, 6, 6, 30, 15, 250, TimeSpan.Zero), Raw(c, "SELECT at FROM stock"));

        var record = service.Get(ExistingDbModels.StockHard, id)!;
        Assert.Equal("12.3456", ((decimal)record["price"]!).ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("12.3456", ((decimal)record["smallPrice"]!).ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(200, record["qty"]);
        Assert.Equal("ab", record["code"]);
        Assert.Equal(new DateTime(2026, 5, 6, 6, 30, 15, 250, DateTimeKind.Utc), record["at"]);
    }
}
