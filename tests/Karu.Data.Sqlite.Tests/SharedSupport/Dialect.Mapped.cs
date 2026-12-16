using Karu.Metamodel;

namespace Karu.Tests;

internal static partial class Dialect
{
    /// <summary>The tables of the mapped read tests (<c>categories</c>, <c>"Customers"</c>, <c>products</c>, <c>"Orders"</c>) with
    /// this provider's column types, as CREATE TABLE statements.</summary>
    public const string MappedReadTablesDdl = """
        CREATE TABLE categories (category_id INTEGER PRIMARY KEY, name TEXT NOT NULL);
        CREATE TABLE "Customers" ("CustomerID" INTEGER PRIMARY KEY, "CompanyName" TEXT NOT NULL);
        CREATE TABLE products (product_id INTEGER PRIMARY KEY, product_name TEXT NOT NULL, category_id INTEGER, unit_price REAL, is_deleted INTEGER);
        CREATE TABLE "Orders" ("OrderID" INTEGER PRIMARY KEY, "CustomerID" INTEGER, "OrderDate" TEXT, "ShipCity" TEXT, "CancelledAt" TEXT);
        """;

    /// <summary>The SQL literal of a boolean in a flag column: <c>1</c>/<c>0</c> here.</summary>
    public static string BoolLiteral(bool value) => value ? "1" : "0";

    /// <summary>The schema of the entity of the mapped write golden tests: none here.</summary>
    public const string? MappedWriteSchema = null;

    /// <summary>A timestamp soft-delete on <c>CancelledAt</c> as the mapped write golden tests declare it.</summary>
    public static readonly SoftDeleteDef MappedStampDelete = new(SoftDeleteKind.Timestamp, "CancelledAt");

    /// <summary>The row of the mapped write golden tests: the company name and an order date in this provider's form (text here).</summary>
    public static IReadOnlyDictionary<string, object?> MappedWriteRow() =>
        new Dictionary<string, object?> { ["companyName"] = "Acme", ["orderDate"] = "2026-01-02 03:04:05.000" };
}
