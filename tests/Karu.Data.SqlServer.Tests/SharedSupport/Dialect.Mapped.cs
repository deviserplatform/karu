using Karu.Metamodel;

namespace Karu.Tests;

internal static partial class Dialect
{
    /// <summary>The tables of the mapped read tests (<c>categories</c>, <c>[Customers]</c>, <c>products</c>, <c>[Orders]</c>) with
    /// this provider's column types, as CREATE TABLE statements. Text columns sort by BIN2, as the legacy-orders fixture does.</summary>
    public const string MappedReadTablesDdl = """
        CREATE TABLE categories (category_id smallint PRIMARY KEY, name varchar(60) COLLATE Latin1_General_100_BIN2 NOT NULL);
        CREATE TABLE [Customers] ([CustomerID] int PRIMARY KEY, [CompanyName] varchar(40) COLLATE Latin1_General_100_BIN2 NOT NULL);
        CREATE TABLE products (product_id int PRIMARY KEY, product_name varchar(40) COLLATE Latin1_General_100_BIN2 NOT NULL, category_id smallint, unit_price decimal(12,2), is_deleted bit);
        CREATE TABLE [Orders] ([OrderID] int PRIMARY KEY, [CustomerID] int, [OrderDate] datetime2(3), [ShipCity] varchar(30) COLLATE Latin1_General_100_BIN2, [CancelledAt] datetime2(3));
        """;

    /// <summary>The SQL literal of a boolean in a flag column: <c>1</c>/<c>0</c> here.</summary>
    public static string BoolLiteral(bool value) => value ? "1" : "0";

    /// <summary>The schema of the entity of the mapped write golden tests: <c>Sales</c> here.</summary>
    public const string? MappedWriteSchema = "Sales";

    /// <summary>A timestamp soft-delete on <c>CancelledAt</c> as the mapped write golden tests declare it (<c>datetime2</c> here,
    /// because <c>timestamp</c> is <c>rowversion</c> on SQL Server).</summary>
    public static readonly SoftDeleteDef MappedStampDelete = new(SoftDeleteKind.Timestamp, "CancelledAt", "datetime2");

    /// <summary>The row of the mapped write golden tests: the company name and an order date in this provider's form (a
    /// <see cref="DateTime"/> of Kind Unspecified here).</summary>
    public static IReadOnlyDictionary<string, object?> MappedWriteRow() =>
        new Dictionary<string, object?> { ["companyName"] = "Acme", ["orderDate"] = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Unspecified) };
}
