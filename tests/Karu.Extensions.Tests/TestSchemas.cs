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

    /// <summary>The input of a reprice command (<c>Catalogue.RepriceProduct</c>), no id.</summary>
    public static EntitySchema RepriceInput { get; } = new("Catalogue.RepriceProduct", [new("percent", FieldKind.Decimal)]);

    /// <summary>The event <c>Catalogue.ProductRepriced { sku, price, percent }</c>.</summary>
    public static EntitySchema ProductRepriced { get; } = new("Catalogue.ProductRepriced",
    [
        new("sku", FieldKind.String),
        new("price", FieldKind.Decimal),
        new("percent", FieldKind.Decimal),
    ]);

    /// <summary>A price-change row: <c>Catalogue.PriceChange { id, product: ref, price, percent }</c>.</summary>
    public static EntitySchema PriceChange { get; } = new("Catalogue.PriceChange",
    [
        new("id", FieldKind.Id),
        new("product", FieldKind.Ref),
        new("price", FieldKind.Decimal),
        new("percent", FieldKind.Decimal),
    ]);

    /// <summary>The catalogue's write targets: Product and PriceChange, and the custom command RepriceProduct.</summary>
    public static SubscriberTargets CatalogueTargets { get; } = new("catalogue", "Catalogue",
        [Product, PriceChange], [new CommandTarget("Catalogue.Product", RepriceInput)]);

    /// <summary>The command handler <c>Catalogue.ApplyPriceChange</c>, named by RepriceProduct.</summary>
    public static ContractSchema ApplyPriceChangeSchema { get; } = new("Catalogue.ApplyPriceChange", ContractKind.CommandHandler,
        Product, null, commands: new Dictionary<string, EntitySchema> { [RepriceInput.QualifiedName] = RepriceInput });

    /// <summary>The event handler <c>Catalogue.RecordPriceChange</c> on ProductRepriced.</summary>
    public static ContractSchema RecordPriceChangeSchema { get; } = new("Catalogue.RecordPriceChange", ContractKind.EventHandler,
        ProductRepriced, null, targets: CatalogueTargets);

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
