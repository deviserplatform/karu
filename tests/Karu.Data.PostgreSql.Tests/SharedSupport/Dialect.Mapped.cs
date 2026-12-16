using Karu.Metamodel;

namespace Karu.Tests;

internal static partial class Dialect
{
    /// <summary>The tables of the mapped read tests (<c>categories</c>, <c>"Customers"</c>, <c>products</c>, <c>"Orders"</c>) with
    /// this provider's column types, as CREATE TABLE statements.</summary>
    public const string MappedReadTablesDdl = """
        CREATE TABLE categories (category_id smallint PRIMARY KEY, name text NOT NULL);
        CREATE TABLE "Customers" ("CustomerID" integer PRIMARY KEY, "CompanyName" text COLLATE "C" NOT NULL);
        CREATE TABLE products (product_id integer PRIMARY KEY, product_name text NOT NULL, category_id smallint, unit_price numeric(12,2), is_deleted boolean);
        CREATE TABLE "Orders" ("OrderID" integer PRIMARY KEY, "CustomerID" integer, "OrderDate" timestamp, "ShipCity" text, "CancelledAt" timestamp);
        """;

    /// <summary>The SQL literal of a boolean in a flag column: <c>true</c>/<c>false</c> here.</summary>
    public static string BoolLiteral(bool value) => value ? "true" : "false";

    /// <summary>The schema of the entity of the mapped write golden tests: <c>Sales</c> here.</summary>
    public const string? MappedWriteSchema = "Sales";

    /// <summary>A timestamp soft-delete on <c>CancelledAt</c> as the mapped write golden tests declare it.</summary>
    public static readonly SoftDeleteDef MappedStampDelete = new(SoftDeleteKind.Timestamp, "CancelledAt", "timestamp");

    /// <summary>The row of the mapped write golden tests: the company name and an order date in this provider's form (a
    /// <see cref="DateTime"/> here).</summary>
    public static IReadOnlyDictionary<string, object?> MappedWriteRow() =>
        new Dictionary<string, object?> { ["companyName"] = "Acme", ["orderDate"] = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Unspecified) };
}
