using Karu.Metamodel;

namespace Karu.Metamodel.Tests;

/// <summary>add-composite-keys task 1.1: <see cref="KeyDef.Composite"/> built from code-built fields.</summary>
public class CompositeKeyDefTests
{
    static FieldDef Make(string name, FieldType type, bool required = true, decimal? max = null, ReferenceTarget? target = null, string? computed = null) =>
        new(name, type, name + (type == FieldType.Ref ? "_id" : ""), new Label(name, name), required: required, max: max, target: target, computed: computed);

    static readonly FieldDef Order = Make("order", FieldType.Ref, target: new ReferenceTarget("Shop.Order", "shop_order"));
    static readonly FieldDef Line = Make("line", FieldType.Int);
    static readonly FieldDef Sku = Make("sku", FieldType.String, max: 20);
    static readonly FieldDef Uuid = Make("shipper", FieldType.Ref, target: new ReferenceTarget("Shop.Shipper", "shop_shipper", KeyType: KeyType.Uuid));

    [Fact]
    public void A_two_part_key_has_each_parts_own_type()
    {
        var key = KeyDef.Composite([Order, Line]);
        Assert.Equal([Order, Line], key.Parts);
        Assert.Equal([KeyType.Int, KeyType.Int], key.PartTypes);
        Assert.Equal((KeySource.Declared, true, KeyGeneration.None, (int?)null), (key.Source, key.Assigned, key.Generation, key.MaxLength));
    }

    [Fact]
    public void A_three_part_key_takes_int_string_and_uuid_reference_types()
    {
        var key = KeyDef.Composite([Uuid, Sku, Line]);
        Assert.Equal([KeyType.Uuid, KeyType.String, KeyType.Int], key.PartTypes);
    }

    [Fact]
    public void Single_throws_on_a_composite_key_and_so_does_Type()
    {
        foreach (var key in new[] { KeyDef.Composite([Order, Line]), KeyDef.Composite([Uuid, Sku, Line]) })
        {
            Assert.Throws<InvalidOperationException>(() => key.Single);
            Assert.Throws<InvalidOperationException>(() => key.Type);
        }
    }

    [Fact]
    public void A_single_key_has_one_part_type()
    {
        var key = KeyDef.Surrogate(FieldDef.PlatformId);
        Assert.Equal([KeyType.Int], key.PartTypes);
        Assert.Same(FieldDef.PlatformId, key.Single);
    }

    [Fact]
    public void A_composite_key_needs_two_distinct_required_stored_parts_of_a_key_type()
    {
        Assert.Throws<ArgumentException>(() => KeyDef.Composite([Order]));
        Assert.Throws<ArgumentException>(() => KeyDef.Composite([Order, Order]));
        Assert.Throws<ArgumentException>(() => KeyDef.Composite([Order, Make("qty", FieldType.Int, required: false)]));
        Assert.Throws<ArgumentException>(() => KeyDef.Composite([Order, Make("note", FieldType.String)]));   // string without max
        Assert.Throws<ArgumentException>(() => KeyDef.Composite([Order, Make("day", FieldType.Date)]));
        Assert.Throws<ArgumentException>(() => KeyDef.Composite([Order, Make("price", FieldType.Decimal)]));
    }

    [Fact]
    public void An_entity_with_a_composite_key_has_no_id_field()
    {
        var qty = Make("quantity", FieldType.Int);
        var e = new EntityDef("shop", "OrderLine", [Order, Line, qty], key: KeyDef.Composite([Order, Line]));
        Assert.Equal(["deletedAt", "order", "line", "quantity"], e.Fields.Select(f => f.Name));
        Assert.Equal(["order", "line"], e.Key.Parts.Select(p => p.Name));
        Assert.Throws<InvalidOperationException>(() => e.Id);
        Assert.Throws<ArgumentException>(() => new EntityDef("shop", "Bad", [Order, qty], key: KeyDef.Composite([Order, Line])));
    }
}
