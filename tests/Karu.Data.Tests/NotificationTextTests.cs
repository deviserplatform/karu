using Karu.Data.Notifications;
using Karu.Data.Records;
using Karu.Metamodel;

namespace Karu.Data.Tests;

/// <summary>add-notifications D6: the message text uses the API text form of RecordJson, strings unquoted.</summary>
public class NotificationTextTests
{
    private static FieldDef F(string name, FieldType type, int scale = 2, IReadOnlyList<string>? values = null) =>
        new(name, type, Naming.Column(name), Label.ForField("catalogue", "Product", name), enumValues: values, precision: 12, scale: scale);

    private static readonly ValueObjectDef Address = new("catalogue", "Address",
        [new FieldDef("city", FieldType.String, "city", Label.ForField("catalogue", "Address", "city")),
         new FieldDef("floor", FieldType.Int, "floor", Label.ForField("catalogue", "Address", "floor"))]);

    private static readonly EntityDef Product = new("catalogue", "Product",
    [
        F("name", FieldType.String), F("price", FieldType.Decimal), F("rate", FieldType.Decimal, 4), F("qty", FieldType.Int),
        F("active", FieldType.Bool), F("released", FieldType.Date), F("updated", FieldType.DateTime),
        F("status", FieldType.Enum, values: ["Draft", "Active"]), F("note", FieldType.String),
        FieldDef.ForValue("billing", Label.ForField("catalogue", "Product", "billing"), Address),
    ]);

    private static NotificationDef Rule(string text, params string[] placeholders) => new("Rule", "catalogue",
        new(NotificationTriggerKind.Event, "Catalogue.ProductCreated"), new(NotificationRecipientKind.Role, "Manager"),
        new Label("catalogue.notifications.rule", text), placeholders);

    private static readonly Dictionary<string, object?> Record = new()
    {
        ["id"] = 42L, ["name"] = "Lamp", ["price"] = 1299.5m, ["rate"] = 0.25m, ["qty"] = 7, ["active"] = true,
        ["released"] = new DateOnly(2026, 11, 11), ["updated"] = new DateTime(2026, 11, 11, 10, 0, 0, DateTimeKind.Utc),
        ["status"] = "Active", ["note"] = null,
        ["billing"] = new Dictionary<string, object?> { ["city"] = "Oslo", ["floor"] = 3 },
    };

    private static string Render(string text) => NotificationText.Render(Rule(text), Product, Record);

    [Fact] public void Decimal_keeps_its_scale() => Assert.Equal("Price 1299.50, rate 0.2500", Render("Price {price}, rate {rate}"));
    [Fact] public void Empty_value_renders_empty() => Assert.Equal("Note: .", Render("Note: {note}."));
    [Fact] public void Missing_key_renders_empty() => Assert.Equal("[]", Render("[{note}]"));
    [Fact] public void Id_is_digits() => Assert.Equal("Product 42", Render("Product {id}"));
    [Fact] public void Int_digits() => Assert.Equal("7 units", Render("{qty} units"));
    [Fact] public void Bool_lowercase() => Assert.Equal("active=true", Render("active={active}"));
    [Fact] public void Date_iso() => Assert.Equal("on 2026-11-11", Render("on {released}"));
    [Fact] public void Datetime_utc_milliseconds() => Assert.Equal("at 2026-11-11T10:00:00.000Z", Render("at {updated}"));
    [Fact] public void Enum_value_name() => Assert.Equal("is Active", Render("is {status}"));
    [Fact] public void String_unquoted() => Assert.Equal("Lamp", Render("{name}"));
    [Fact] public void Value_parts() => Assert.Equal("Oslo, floor 3", Render("{billing.city}, floor {billing.floor}"));
    [Fact] public void Repeated_placeholder_is_replaced_everywhere() => Assert.Equal("Lamp and Lamp", Render("{name} and {name}"));
    [Fact] public void Text_without_placeholders_is_unchanged() => Assert.Equal("Nothing to fill in.", Render("Nothing to fill in."));

    [Fact]
    public void Matches_the_record_json_text_of_every_scalar()
    {
        var json = RecordJson.ToJson(Product, Record);
        foreach (var name in new[] { "price", "rate", "qty", "released", "updated", "status", "name", "id" })
        {
            var expected = Convert.ToString(json[name], System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal(expected, Render("{" + name + "}"));
        }
    }
}
