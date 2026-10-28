using System.Text.RegularExpressions;

namespace Karu.DataAccess;

/// <summary>Field types the runtime knows how to bind and convert. Platform-owned.</summary>
public enum FieldType { Id, String, Int, Decimal, Bool, Date, DateTime, Enum, Ref }

public sealed record FieldDef(
    string Name,
    FieldType Type,
    string Column,
    string? RefEntity = null,
    IReadOnlyList<string>? EnumValues = null,
    int Scale = 2);

public sealed class EntityDef
{
    private static readonly Regex SafeIdentifier = new("^[a-z_][a-z0-9_]*$", RegexOptions.Compiled);

    public string Module { get; }
    public string Name { get; }
    public string Table { get; }
    public IReadOnlyDictionary<string, FieldDef> Fields { get; }
    public FieldDef Id => Fields["id"];

    public EntityDef(string module, string name, string table, params FieldDef[] fields)
    {
        // Defence in depth: identifiers that reach SQL come only from here, and must be boring.
        if (!SafeIdentifier.IsMatch(table)) throw new ArgumentException($"Unsafe table name '{table}'");
        foreach (var f in fields)
            if (!SafeIdentifier.IsMatch(f.Column)) throw new ArgumentException($"Unsafe column name '{f.Column}'");
        Module = module;
        Name = name;
        Table = table;
        Fields = fields.ToDictionary(f => f.Name, StringComparer.Ordinal);
        if (!Fields.ContainsKey("id")) throw new ArgumentException($"Entity {name} has no id field");
    }
}

public sealed class Metamodel
{
    public IReadOnlyDictionary<string, EntityDef> Entities { get; }

    public Metamodel(params EntityDef[] entities) =>
        Entities = entities.ToDictionary(e => e.Name, StringComparer.Ordinal);

    public EntityDef Get(string name) =>
        Entities.TryGetValue(name, out var e) ? e : throw new QueryValidationException($"Unknown entity '{name}'");
}

/// <summary>Hard-coded metamodel for the pilot slice (Catalogue, Customers, Orders).</summary>
public static class PilotModel
{
    public static readonly string[] OrderStatuses = ["Draft", "Submitted", "Approved", "Rejected"];

    public static Metamodel Build() => new(
        new EntityDef("Catalogue", "Product", "products",
            new FieldDef("id", FieldType.Id, "id"),
            new FieldDef("sku", FieldType.String, "sku"),
            new FieldDef("name", FieldType.String, "name"),
            new FieldDef("price", FieldType.Decimal, "price"),
            new FieldDef("active", FieldType.Bool, "active"),
            new FieldDef("launchedOn", FieldType.Date, "launched_on")),
        new EntityDef("Customers", "Customer", "customers",
            new FieldDef("id", FieldType.Id, "id"),
            new FieldDef("name", FieldType.String, "name"),
            new FieldDef("email", FieldType.String, "email"),
            new FieldDef("region", FieldType.String, "region"),
            new FieldDef("vip", FieldType.Bool, "vip")),
        new EntityDef("Orders", "Order", "orders",
            new FieldDef("id", FieldType.Id, "id"),
            new FieldDef("number", FieldType.String, "number"),
            new FieldDef("customer", FieldType.Ref, "customer_id", RefEntity: "Customer"),
            new FieldDef("status", FieldType.Enum, "status", EnumValues: OrderStatuses),
            new FieldDef("total", FieldType.Decimal, "total"),
            new FieldDef("orderedAt", FieldType.DateTime, "ordered_at"),
            new FieldDef("deliveryDate", FieldType.Date, "delivery_date"),
            new FieldDef("priority", FieldType.Int, "priority"),
            new FieldDef("note", FieldType.String, "note")),
        new EntityDef("Orders", "OrderLine", "order_lines",
            new FieldDef("id", FieldType.Id, "id"),
            new FieldDef("order", FieldType.Ref, "order_id", RefEntity: "Order"),
            new FieldDef("product", FieldType.Ref, "product_id", RefEntity: "Product"),
            new FieldDef("quantity", FieldType.Int, "quantity"),
            new FieldDef("unitPrice", FieldType.Decimal, "unit_price")));
}
