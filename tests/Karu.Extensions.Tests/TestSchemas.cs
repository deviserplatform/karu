using Karu.Extensions.Sdk;

namespace Karu.Extensions.Tests;

/// <summary>Hand-built schemas shaped like the sample's Catalogue.Product, plus a stored computed field.</summary>
static class TestSchemas
{
    public static EntitySchema Product { get; } = new("Catalogue.Product",
    [
        new("id", FieldKind.Id),
        new("sku", FieldKind.String),
        new("name", FieldKind.String),
        new("price", FieldKind.Decimal),
        new("warrantyMonths", FieldKind.Int),
        new("active", FieldKind.Bool),
        new("releasedOn", FieldKind.Date),
        new("updatedAt", FieldKind.DateTime),
        new("status", FieldKind.Enum),
        new("brand", FieldKind.Ref),
        new("premium", FieldKind.Bool, IsComputed: true),
    ]);

    public const string KnownFields = "id, sku, name, price, warrantyMonths, active, releasedOn, updatedAt, status, brand, premium";

    public static EntityRecord Record(string json, bool forCalculation = false)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        return EntityRecord.FromJson(Product, doc.RootElement, forCalculation);
    }

    public static System.Text.Json.JsonElement Json(string json)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }
}
