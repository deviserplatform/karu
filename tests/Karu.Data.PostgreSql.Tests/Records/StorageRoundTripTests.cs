using System.Text.Json;
using Karu.Data.Query;
using Karu.Data.Records;
using Karu.Metamodel;

namespace Karu.Data.PostgreSql.Tests.Records;

/// <summary>postgresql-dialect storage scenarios through the record service: decimal scale, 28 digits, UTC datetimes.</summary>
public class StorageRoundTripTests
{
    private static readonly EntityDef Measure = new("catalogue", "Measure",
    [
        TestSupport.Field("price", FieldType.Decimal, precision: 12, scale: 2),
        TestSupport.Field("amount", FieldType.Decimal, precision: 28, scale: 4),
        TestSupport.Field("takenAt", FieldType.DateTime),
        TestSupport.Field("day", FieldType.Date, required: false),
    ]);

    private static (RecordService Service, Karu.Data.Records.Record Created, Karu.Data.Records.Record Listed) CreateAndList(PgSchema schema, string json)
    {
        using (var c = schema.Open()) QueryAndWriteTests.CreateTables(schema.Provider, c, Measure);
        var service = new RecordService(schema.Provider, new AppModel("backoffice", "Back office",
            [new FeatureDef("catalogue", "Catalogue", [Measure], [])], new DataSourceDef("default", "postgresql", null)));
        var created = service.Create(Measure, JsonDocument.Parse(json).RootElement);
        Assert.True(created.IsValid, string.Join("; ", created.Errors));
        var listed = Assert.Single(service.List(Measure, new ListRequest()).Items);
        return (service, created.Record!, listed);
    }

    private const string Body =
        """{"price":"150","amount":"123456789012345678901234.5678","takenAt":"2026-10-28T09:05:00+01:00","day":"2026-10-28"}""";

    [PostgresFact]
    public void Decimal_keeps_its_scale()
    {
        using var schema = new PgSchema();
        var (_, created, listed) = CreateAndList(schema, Body);
        foreach (var r in new[] { created, listed })
        {
            Assert.Equal(150.00m, (decimal)r["price"]!);
            Assert.Equal("150.00", ((decimal)r["price"]!).ToString(System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equal("150.00", RecordJson.ToJson(Measure, r)["price"]);
        }
        using var c = schema.Open();
        Assert.Equal("150.00", TestSupport.Scalar(c, "SELECT price::text FROM catalogue_measure"));
    }

    [PostgresFact]
    public void Large_decimal_beyond_sqlite_limit_round_trips_exactly()
    {
        using var schema = new PgSchema();
        var (_, created, listed) = CreateAndList(schema, Body);
        foreach (var r in new[] { created, listed })
        {
            Assert.Equal(123456789012345678901234.5678m, (decimal)r["amount"]!);
            Assert.Equal("123456789012345678901234.5678", RecordJson.ToJson(Measure, r)["amount"]);
        }
        using var c = schema.Open();
        Assert.Equal("123456789012345678901234.5678", TestSupport.Scalar(c, "SELECT amount::text FROM catalogue_measure"));
    }

    [PostgresFact]
    public void Datetime_is_stored_and_read_in_utc()
    {
        using var schema = new PgSchema();
        var (_, created, listed) = CreateAndList(schema, Body);
        var expected = new DateTime(2026, 10, 28, 8, 5, 0, DateTimeKind.Utc);
        foreach (var r in new[] { created, listed })
        {
            var at = Assert.IsType<DateTime>(r["takenAt"]);
            Assert.Equal(expected, at);
            Assert.Equal(DateTimeKind.Utc, at.Kind);
            Assert.Equal("2026-10-28T08:05:00.000Z", RecordJson.ToJson(Measure, r)["takenAt"]);
            Assert.Equal(new DateOnly(2026, 10, 28), r["day"]);
        }
        using var c = schema.Open();
        Assert.Equal(true, TestSupport.Scalar(c, "SELECT taken_at = '2026-10-28T08:05:00Z'::timestamptz FROM catalogue_measure"));
        Assert.Equal("timestamp with time zone", TestSupport.Scalar(c,
            "SELECT data_type FROM information_schema.columns WHERE table_schema = current_schema() AND table_name = 'catalogue_measure' AND column_name = 'taken_at'"));
    }
}
