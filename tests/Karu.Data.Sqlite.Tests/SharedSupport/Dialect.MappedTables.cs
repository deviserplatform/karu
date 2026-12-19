namespace Karu.Tests;

internal static partial class Dialect
{
    /// <summary>SQL returning the stored size in bytes of the <c>char(8)</c> customer code of customer 1 (legacy-orders fixture).</summary>
    public const string CustomerCodeBytesSql = """SELECT length(CAST("CustomerCode" AS BLOB)) FROM "Customers" WHERE "CustomerID" = 1""";

    /// <summary>The size <see cref="CustomerCodeBytesSql"/> returns for the code <c>ALFKI</c>: SQLite stores it as written.</summary>
    public const int StoredCustomerCodeBytes = 5;

    /// <summary>The column types of the hand-written tables of the shared key and mapped-record scenarios.</summary>
    internal static readonly ScenarioTypes MappedTypes = new(
        Uuid: "TEXT", UuidDefault: "DEFAULT (lower(hex(randomblob(4)) || '-' || hex(randomblob(2)) || '-4' || substr(hex(randomblob(2)), 2) || '-a' || substr(hex(randomblob(2)), 2) || '-' || hex(randomblob(6))))",
        Text: "TEXT", ShortText: "TEXT", PlainText: "text", Key: "TEXT", TagKey: "TEXT", Int: "INTEGER", BigInt: "INTEGER", Identity: "INTEGER",
        Timestamp: "TEXT", Decimal: "REAL", Bool: "INTEGER", SmallInt: "INTEGER",
        IdentityKey: _ => "INTEGER PRIMARY KEY", SequenceDdl: "");

    /// <summary>How the mapped write golden files print a parameter value of a type that only this provider binds, or null for
    /// every other value (the printer then uses its own cases).</summary>
    public static string? MappedParameterText(object value) => null;

    /// <summary>SQL for the text of the uuid column <paramref name="column"/> (already quoted) as the scenarios compare it: lowercase
    /// canonical text. SQL Server renders a <c>uniqueidentifier</c> in upper case, so it lowers the text.</summary>
    public static string UuidText(string column) => $"CAST({column} AS text)";
}
