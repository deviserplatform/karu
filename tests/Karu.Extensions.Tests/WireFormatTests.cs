using System.Text;
using System.Text.Json;
using Karu.Extensions.Sdk;
using static Karu.Extensions.Tests.TestSchemas;

namespace Karu.Extensions.Tests;

public class WireFormatTests
{
    static string Write(FieldKind kind, object? value)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer)) WireFormat.Write(writer, kind, value);
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    static object? Read(FieldKind kind, string json) => WireFormat.Read(kind, Json(json));

    [Fact]
    public void ExactDecimalRoundTripsAsRawJsonText()
    {
        Assert.Equal("3703703670370390.32", Write(FieldKind.Decimal, 3703703670370390.32m));
        var back = (decimal)Read(FieldKind.Decimal, "3703703670370390.32")!;
        Assert.Equal(3703703670370390.32m, back);
        Assert.Equal("3703703670370390.32", Write(FieldKind.Decimal, back));
        Assert.Equal("1299.00", Write(FieldKind.Decimal, (decimal)Read(FieldKind.Decimal, "1299.00")!)); // scale kept
        Assert.Equal("0.1", Write(FieldKind.Decimal, 0.1m)); // never through double
    }

    [Fact]
    public void Dates()
    {
        Assert.Equal("\"2026-03-01\"", Write(FieldKind.Date, new DateOnly(2026, 3, 1)));
        Assert.Equal(new DateOnly(2026, 3, 1), Read(FieldKind.Date, "\"2026-03-01\""));
        Assert.Throws<WireFormatException>(() => Read(FieldKind.Date, "\"01/03/2026\""));
        Assert.Throws<WireFormatException>(() => Read(FieldKind.Date, "\"2026-03-01T00:00:00Z\""));
    }

    [Fact]
    public void UtcDateTimesWithZ()
    {
        var at = new DateTime(2026, 11, 2, 9, 30, 15, 250, DateTimeKind.Utc);
        Assert.Equal("\"2026-11-02T09:30:15.250Z\"", Write(FieldKind.DateTime, at));
        Assert.Equal("\"2026-11-02T09:30:15.250Z\"", Write(FieldKind.DateTime, new DateTimeOffset(at).ToOffset(TimeSpan.FromHours(1))));
        Assert.Equal("\"2026-11-02T09:30:15.000Z\"", Write(FieldKind.DateTime, new DateTime(2026, 11, 2, 9, 30, 15, DateTimeKind.Unspecified)));
        var read = (DateTime)Read(FieldKind.DateTime, "\"2026-11-02T09:30:15.250Z\"")!;
        Assert.Equal(at, read);
        Assert.Equal(DateTimeKind.Utc, read.Kind);
        Assert.Equal(new DateTime(2026, 11, 2, 9, 30, 15, DateTimeKind.Utc), Read(FieldKind.DateTime, "\"2026-11-02T09:30:15Z\""));
        Assert.Equal("a datetime value must be a UTC ISO 8601 string ending in Z, not String \"2026-11-02T09:30:15\"",
            Assert.Throws<WireFormatException>(() => Read(FieldKind.DateTime, "\"2026-11-02T09:30:15\"")).Message);
        Assert.Throws<WireFormatException>(() => Read(FieldKind.DateTime, "\"2026-11-02T09:30:15+01:00\""));
    }

    [Fact]
    public void EnumsAsStrings()
    {
        Assert.Equal("\"Active\"", Write(FieldKind.Enum, "Active"));
        Assert.Equal("Active", Read(FieldKind.Enum, "\"Active\""));
        Assert.Equal("an enum value must be a JSON string, not Number 1",
            Assert.Throws<WireFormatException>(() => Read(FieldKind.Enum, "1")).Message);
    }

    [Fact]
    public void ScalarsReferencesAndNull()
    {
        Assert.Equal("7", Write(FieldKind.Id, 7L));
        Assert.Equal(7L, Read(FieldKind.Id, "7"));
        Assert.Equal("24", Write(FieldKind.Int, 24));
        Assert.Equal(24, Read(FieldKind.Int, "24"));
        Assert.Equal("true", Write(FieldKind.Bool, true));
        Assert.Equal(false, Read(FieldKind.Bool, "false"));
        Assert.Equal("\"TV-55\"", Write(FieldKind.String, "TV-55"));
        Assert.Equal("""{"id":3,"display":"Lumina"}""", Write(FieldKind.Ref, new RecordRef(3, "Lumina")));
        Assert.Equal(new RecordRef(3, "Lumina"), Read(FieldKind.Ref, """{"id":3,"display":"Lumina"}"""));
        Assert.Throws<WireFormatException>(() => Read(FieldKind.Ref, """{"id":3}"""));
        Assert.Throws<WireFormatException>(() => Read(FieldKind.Ref, """{"id":3,"display":"L","x":1}"""));
        Assert.Throws<WireFormatException>(() => Read(FieldKind.Ref, "3"));
        foreach (var kind in Enum.GetValues<FieldKind>())
        {
            Assert.Equal("null", Write(kind, null));
            Assert.Null(Read(kind, "null"));
        }
    }

    [Fact]
    public void WrongValueTypeIsRefused()
    {
        Assert.Equal("a bool value cannot be written from a String",
            Assert.Throws<WireFormatException>(() => Write(FieldKind.Bool, "true")).Message);
        Assert.Throws<WireFormatException>(() => Write(FieldKind.Int, 1.5m));
        Assert.Throws<WireFormatException>(() => Read(FieldKind.Int, "2147483648"));
        Assert.Throws<WireFormatException>(() => Read(FieldKind.Bool, "\"true\""));
    }

    [Fact]
    public void ClrTypesAndNames()
    {
        Assert.Equal(typeof(long), WireFormat.ClrType(FieldKind.Id));
        Assert.Equal(typeof(string), WireFormat.ClrType(FieldKind.Enum));
        Assert.Equal(typeof(DateOnly), WireFormat.ClrType(FieldKind.Date));
        Assert.Equal(typeof(RecordRef), WireFormat.ClrType(FieldKind.Ref));
        Assert.Equal("datetime", WireFormat.TypeName(FieldKind.DateTime));
    }

    [Fact]
    public void RecordJsonUsesTheWireFormat()
    {
        var json = Record("""{"price":1299.00,"updatedAt":"2026-11-02T09:30:15.250Z","brand":{"id":3,"display":"Lumina"}}""").ToJson();
        Assert.Equal(JsonValueKind.Number, json.GetProperty("price").ValueKind);
        Assert.Equal("1299.00", json.GetProperty("price").GetRawText());
        Assert.Equal("2026-11-02T09:30:15.250Z", json.GetProperty("updatedAt").GetString());
        Assert.Equal(3, json.GetProperty("brand").GetProperty("id").GetInt64());
    }
}
