namespace Karu.Tests;

/// <summary>Members of the record tests that are not tied to the <c>.sql</c> query files.</summary>
internal static partial class Dialect
{
    /// <summary>A SQL literal (quotes included) for a <c>deleted_at</c> value, the same instant on every provider.</summary>
    public const string DeletedAtLiteral = "'2026-10-29T10:00:00Z'";

    /// <summary>SQL returning 1 when the table <paramref name="table"/> exists in the current schema, else 0.</summary>
    public static string TableExistsSql(string table) =>
        $"SELECT COUNT_BIG(*) FROM information_schema.tables WHERE table_schema = SCHEMA_NAME() AND table_name = '{table}'";
}
