using Karu.Data.Migrations;
using Karu.Metamodel;

namespace Karu.Data.Tests.Migrations;

public class SnapshotTests
{
    private static FieldDef F(string name, FieldType type, bool unique = false, bool required = true) =>
        new(name, type, Naming.Column(name), Label.ForField("catalogue", "Product", name), required, unique);

    internal static EntityDef Product(params FieldDef[] extra) => new("catalogue", "Product",
        [F("sku", FieldType.String, unique: true), F("price", FieldType.Decimal), F("warrantyMonths", FieldType.Int), .. extra]);

    [Fact]
    public void Computing_twice_gives_identical_bytes()
    {
        var a = ModelSnapshot.From([Product()]).ToJson();
        var b = ModelSnapshot.From([Product()]).ToJson();
        Assert.Equal(System.Text.Encoding.UTF8.GetBytes(a), System.Text.Encoding.UTF8.GetBytes(b));
        Assert.DoesNotContain('\r', a);
        Assert.EndsWith("}\n", a);
    }

    [Fact]
    public void Format_is_declaration_ordered_with_two_space_indent()
    {
        var json = ModelSnapshot.From([Product()]).ToJson();
        Assert.StartsWith("{\n  \"formatVersion\": 1,\n  \"tables\": [\n    {\n      \"entity\": \"Catalogue.Product\",\n      \"table\": \"catalogue_product\",\n      \"columns\": [\n        { \"name\": \"id\"", json);
        Assert.True(json.IndexOf("\"sku\"") < json.IndexOf("\"price\"") && json.IndexOf("\"price\"") < json.IndexOf("\"warrantyMonths\""));
        Assert.Contains("{ \"name\": \"price\", \"fieldType\": \"decimal\", \"required\": true, \"unique\": false, \"precision\": 15, \"scale\": 2 }", json);
    }

    [Fact]
    public void Round_trips_through_json()
    {
        var snap = ModelSnapshot.From([Product()]);
        Assert.Equal(snap.ToJson(), ModelSnapshot.Parse(snap.ToJson()).ToJson());
        Assert.Equal("{\n  \"formatVersion\": 1,\n  \"tables\": []\n}\n", ModelSnapshot.Empty.ToJson());
    }

    [Fact]
    public void Checksum_ignores_line_ending_style()
    {
        Assert.Equal(Checksum.Of("a\nb\n"), Checksum.Of("a\r\nb\r\n"));
        Assert.NotEqual(Checksum.Of("a\nb\n"), Checksum.Of("a\nc\n"));
        Assert.Equal(64, Checksum.Of("x").Length);
    }
}
