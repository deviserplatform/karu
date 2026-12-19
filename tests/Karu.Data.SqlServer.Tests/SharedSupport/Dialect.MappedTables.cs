namespace Karu.Tests;

internal static partial class Dialect
{
    /// <summary>SQL returning the stored size in bytes of the <c>char(8)</c> customer code of customer 1 (legacy-orders fixture).</summary>
    public const string CustomerCodeBytesSql = """SELECT DATALENGTH([CustomerCode]) FROM [Customers] WHERE [CustomerID] = 1""";

    /// <summary>The size <see cref="CustomerCodeBytesSql"/> returns for the code <c>ALFKI</c>: padded to 8 by SQL Server.</summary>
    public const int StoredCustomerCodeBytes = 8;

    /// <summary>The column types of the hand-written tables of the shared key and mapped-record scenarios. Text is nvarchar in the
    /// byte-order collation (the key tests store non-ASCII text); a generated 64-bit key is IDENTITY (the shared tests insert explicit
    /// ids through <see cref="SharedSqlAdapter"/>). A key of at most 20 characters is <c>nvarchar(40)</c>: <c>nvarchar(n)</c> counts UTF-16
    /// units and the key tests store 20 supplementary characters, which are 40 units.</summary>
    internal static readonly ScenarioTypes MappedTypes = new(
        Uuid: "uniqueidentifier", UuidDefault: "DEFAULT NEWID()", Text: "nvarchar(200) COLLATE Latin1_General_100_BIN2",
        ShortText: "nvarchar(50) COLLATE Latin1_General_100_BIN2", PlainText: "nvarchar(200) COLLATE Latin1_General_100_BIN2",
        Key: "nvarchar(40) COLLATE Latin1_General_100_BIN2", TagKey: "nvarchar(40) COLLATE Latin1_General_100_BIN2", Int: "int", BigInt: "bigint",
        Identity: "bigint IDENTITY(1,1)", Timestamp: "datetime2(3)", Decimal: "decimal(12,2)", Bool: "bit", SmallInt: "smallint",
        IdentityKey: type => $"{type} IDENTITY(1,1) PRIMARY KEY",
        SequenceDdl: "CREATE SEQUENCE employee_seq AS bigint START WITH 100; CREATE TABLE employees (employee_id int PRIMARY KEY, name nvarchar(200) COLLATE Latin1_General_100_BIN2 NOT NULL);");

    /// <summary>How the mapped write golden files print a parameter value of a type that only this provider binds (<see cref="Karu.Data.SqlServer.SqlServerDateTimeParameter"/>: the inner time and the parameter type), or null for
    /// every other value (the printer then uses its own cases).</summary>
    public static string? MappedParameterText(object value) => value is Karu.Data.SqlServer.SqlServerDateTimeParameter p
        ? $"{p.Value:yyyy-MM-dd HH:mm:ss} ({p.DbType})" : null;

    /// <summary>SQL for the text of the uuid column <paramref name="column"/> (already quoted) as the scenarios compare it: lowercase
    /// canonical text. SQL Server renders a <c>uniqueidentifier</c> in upper case, so it lowers the text.</summary>
    public static string UuidText(string column) => $"LOWER(CAST({column} AS nvarchar(36)))";
}
