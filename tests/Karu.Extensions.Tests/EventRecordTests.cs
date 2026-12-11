using Karu.Extensions.Sdk;
using static Karu.Extensions.Tests.TestSchemas;

namespace Karu.Extensions.Tests;

public class EventRecordTests
{
    const string Wire =
        """{"event":"Catalogue.ProductRepriced","source":{"entity":"Catalogue.Product","id":7},"fields":{"sku":"TV-55","price":110.00,"percent":10}}""";

    static EventRecord Repriced() => EventRecord.Create(ProductRepriced, "Catalogue.Product", 7,
        new Dictionary<string, object?> { ["sku"] = "TV-55", ["price"] = 110.00m, ["percent"] = 10m });

    [Fact]
    public void ReadAnEvent()
    {
        var e = Repriced();
        Assert.Equal(110.00m, e.Get<decimal>("price"));
        Assert.Equal(7L, e.SourceId);
        Assert.Equal("Catalogue.Product", e.SourceEntity);
        Assert.Equal("Catalogue.ProductRepriced", e.Event);
        Assert.Equal("TV-55", e.Get<string>("sku"));
        Assert.Same(ProductRepriced, e.Schema);
    }

    [Fact]
    public void WireFormatRoundTrip()
    {
        Assert.Equal(Wire, Repriced().ToString());
        Assert.Equal(Wire, Repriced().ToJson().GetRawText());
        var back = EventRecord.FromJson(ProductRepriced, Json(Wire));
        Assert.Equal(Wire, back.ToString());
        Assert.Equal(110.00m, back.Get<decimal>("price"));
        Assert.Equal(7L, back.SourceId);
        Assert.Equal("Catalogue.ProductRepriced", EventRecord.ReadEventName(Json(Wire)));
    }

    [Fact]
    public void MissingFieldsAreNull()
    {
        var e = EventRecord.FromJson(ProductRepriced,
            Json("""{"event":"Catalogue.ProductRepriced","source":{"entity":"Catalogue.Product","id":7},"fields":{"price":1}}"""));
        Assert.True(e.IsNull("sku"));
        Assert.Null(e.Get<decimal?>("percent"));
        Assert.False(e.IsNull("price"));
        Assert.Equal(
            """{"event":"Catalogue.ProductRepriced","source":{"entity":"Catalogue.Product","id":7},"fields":{"sku":null,"price":1,"percent":null}}""",
            e.ToString());
    }

    [Fact]
    public void MisspeltFieldGetsTheRecordApisMessage()
    {
        var e = Repriced();
        Assert.Equal("Entity 'Catalogue.ProductRepriced' has no field 'prise'. Did you mean 'price'? Known fields: sku, price, percent.",
            Assert.Throws<UnknownFieldException>(() => e.Get<decimal>("prise")).Message);
        Assert.Throws<UnknownFieldException>(() => e.IsNull("prise"));
        Assert.Equal("Catalogue.ProductRepriced.price is decimal; read it as Decimal, not as Int32.",
            Assert.Throws<FieldTypeException>(() => e.Get<int>("price")).Message);
        Assert.Throws<UnknownFieldException>(() => EventRecord.Create(ProductRepriced, "Catalogue.Product", 7,
            new Dictionary<string, object?> { ["prise"] = 1m }));
        Assert.Throws<FieldTypeException>(() => EventRecord.Create(ProductRepriced, "Catalogue.Product", 7,
            new Dictionary<string, object?> { ["price"] = "1" }));
        Assert.Throws<UnknownFieldException>(() => EventRecord.FromJson(ProductRepriced,
            Json("""{"event":"Catalogue.ProductRepriced","source":{"entity":"Catalogue.Product","id":7},"fields":{"prise":1}}""")));
    }

    [Fact]
    public void FromJsonIsStrict()
    {
        Assert.Equal("a subscriber input is for event 'Catalogue.ProductArchived', not 'Catalogue.ProductRepriced'",
            Assert.Throws<WireFormatException>(() => EventRecord.FromJson(ProductRepriced,
                Json("""{"event":"Catalogue.ProductArchived","source":{"entity":"Catalogue.Product","id":7},"fields":{}}"""))).Message);
        foreach (var bad in new[]
        {
            """[]""",
            """{"source":{"entity":"Catalogue.Product","id":7},"fields":{}}""",
            """{"event":"Catalogue.ProductRepriced","fields":{}}""",
            """{"event":"Catalogue.ProductRepriced","source":{"entity":"Catalogue.Product","id":7}}""",
            """{"event":"Catalogue.ProductRepriced","source":{"entity":"Catalogue.Product","id":7},"fields":{},"extra":1}""",
            """{"event":"Catalogue.ProductRepriced","source":{"entity":"Catalogue.Product"},"fields":{}}""",
            """{"event":"Catalogue.ProductRepriced","source":{"entity":"Catalogue.Product","id":0},"fields":{}}""",
            """{"event":"Catalogue.ProductRepriced","source":{"entity":"Catalogue.Product","id":true},"fields":{}}""",
            """{"event":"Catalogue.ProductRepriced","source":{"entity":"Catalogue.Product","id":""},"fields":{}}""",
            """{"event":"Catalogue.ProductRepriced","source":{"entity":"Catalogue.Product","id":7,"x":1},"fields":{}}""",
            """{"event":"Catalogue.ProductRepriced","source":{"entity":"Catalogue.Product","id":7},"fields":[]}""",
            """{"event":1,"source":{"entity":"Catalogue.Product","id":7},"fields":{}}""",
        })
            Assert.Throws<WireFormatException>(() => EventRecord.ReadEventName(Json(bad)));
        Assert.Throws<WireFormatException>(() => EventRecord.FromJson(ProductRepriced,
            Json("""{"event":"Catalogue.ProductRepriced","source":{"entity":"Catalogue.Product","id":7},"fields":{"price":"1"}}""")));
    }

    [Fact]
    public void ConstructionGuards()
    {
        var none = new Dictionary<string, object?>();
        Assert.Throws<ArgumentException>(() => EventRecord.Create(Product, "Catalogue.Product", 7, none)); // id, enum, ref, computed
        Assert.Throws<ArgumentException>(() => EventRecord.Create(new EntitySchema("C.E", [new("s", FieldKind.Enum)]), "C.P", 7, none));
        Assert.Throws<ArgumentException>(() => EventRecord.Create(new EntitySchema("C.E", [new("r", FieldKind.Ref)]), "C.P", 7, none));
        Assert.Throws<ArgumentException>(() => EventRecord.Create(new EntitySchema("C.E", [new("c", FieldKind.Bool, IsComputed: true)]), "C.P", 7, none));
        Assert.Throws<ArgumentException>(() => EventRecord.Create(ProductRepriced, "", 7, none));
        Assert.Throws<ArgumentOutOfRangeException>(() => EventRecord.Create(ProductRepriced, "Catalogue.Product", 0, none));
        Assert.Throws<ArgumentException>(() => EventRecord.FromJson(Product, Json(Wire)));
        Assert.Throws<ArgumentNullException>(() => SubscriberInput.Write(null!));
    }
}
