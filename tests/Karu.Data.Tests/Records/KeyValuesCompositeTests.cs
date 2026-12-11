using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Data.Tests.Records;

/// <summary>add-composite-keys task 1.1: key values of a composite key (design D2).</summary>
public class KeyValuesCompositeTests
{
    static FieldDef Make(string name, FieldType type, decimal? max = null, ReferenceTarget? target = null) =>
        new(name, type, name + (type == FieldType.Ref ? "_id" : ""), new Label(name, name), required: true, max: max, target: target);

    static readonly FieldDef Order = Make("order", FieldType.Ref, target: new ReferenceTarget("Shop.Order", "shop_order"));
    static readonly FieldDef Product = Make("product", FieldType.Int);
    static readonly FieldDef Sku = Make("sku", FieldType.String, max: 20);

    static readonly KeyDef RefAndInt = KeyDef.Composite([Order, Product]);
    static readonly KeyDef IntAndString = KeyDef.Composite([Product, Sku]);

    [Fact]
    public void A_reference_and_int_key_round_trips()
    {
        var row = new Dictionary<string, object?> { ["order"] = 10248L, ["product"] = 11L, ["quantity"] = 5L };
        var key = KeyValues.KeyOf(RefAndInt, row);
        Assert.Equal(RecordKey.Of(10248L, 11L), key);
        Assert.Equal("10248,11", key.Text);
        Assert.Equal(new object[] { 10248L, 11L }, KeyValues.RawParts(RefAndInt, key));
    }

    [Fact]
    public void An_int_and_string_key_round_trips_and_escapes_the_text()
    {
        var row = new Dictionary<string, object?> { ["product"] = 7L, ["sku"] = "A,B/C" };
        var key = KeyValues.KeyOf(IntAndString, row);
        Assert.Equal(RecordKey.Of(7L, "A,B/C"), key);
        Assert.Equal(new object[] { 7L, "A,B/C" }, KeyValues.RawParts(IntAndString, key));
        Assert.True(RecordKey.TryParse(key.Text, IntAndString.PartTypes.Select(KeyValues.PartType).ToArray(), out var parsed));
        Assert.Equal(key, parsed);
    }

    [Fact]
    public void A_single_key_reads_its_part_from_the_row()
    {
        var row = new Dictionary<string, object?> { ["id"] = 5L };
        Assert.Equal(RecordKey.Of(5L), KeyValues.KeyOf(KeyDef.Surrogate(FieldDef.PlatformId), row));
        Assert.Equal(new object[] { 5L }, KeyValues.RawParts(KeyDef.Surrogate(FieldDef.PlatformId), RecordKey.Of(5L)));
    }

    [Fact]
    public void KeyOf_with_one_raw_value_throws_for_a_composite_key_naming_the_row_overload()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => KeyValues.KeyOf(RefAndInt, 5L));
        Assert.Contains("IReadOnlyDictionary<string, object?>", ex.Message);
    }

    [Fact]
    public void A_missing_part_or_a_part_of_the_wrong_type_is_refused()
    {
        Assert.Throws<ArgumentException>(() => KeyValues.KeyOf(RefAndInt, new Dictionary<string, object?> { ["order"] = 1L }));
        Assert.Throws<ArgumentException>(() => KeyValues.KeyOf(RefAndInt, new Dictionary<string, object?> { ["order"] = 1L, ["product"] = "x" }));
        Assert.Throws<InvalidCastException>(() => KeyValues.RawParts(RefAndInt, RecordKey.Of(1L, "x")));
        Assert.Throws<InvalidCastException>(() => KeyValues.RawParts(RefAndInt, RecordKey.Of(1L)));
    }
}
