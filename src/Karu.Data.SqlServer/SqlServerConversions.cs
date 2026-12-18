using Karu.Data.Schema;
using Karu.Metamodel;

namespace Karu.Data.SqlServer;

/// <summary>The expressions of add-sqlserver-migrations D3: automatic (<see cref="ConversionKind.Cast"/>) conversions to text
/// that store the same values as SQLite's and PostgreSQL's (bool as <c>true</c>/<c>false</c>, decimal with the field's scale,
/// date <c>yyyy-MM-dd</c>, datetime as UTC <c>yyyy-MM-dd HH:mm:ss.fff</c>, NULL kept). SQL Server has no
/// <c>ALTER COLUMN ... USING</c>, so the generator writes the expression into a replacement column.</summary>
public static class SqlServerConversions
{
    /// <summary>The expression converting the quoted old column <paramref name="column"/> from <paramref name="old"/> to
    /// text (<c>nvarchar(max)</c>). A conversion to <c>decimal</c> has no expression: it is an <c>ALTER COLUMN</c>.</summary>
    /// <exception cref="NotSupportedException">Any pair but int, decimal, bool, date and datetime to string.</exception>
    public static string Expression(FieldDef old, FieldDef @new, string column)
    {
        ArgumentNullException.ThrowIfNull(old);
        ArgumentNullException.ThrowIfNull(@new);
        return (old.Type, @new.Type) switch
        {
            // decimal(p,s) prints exactly s digits, like SQLite's printf('%.<s>f').
            (FieldType.Int or FieldType.Decimal, FieldType.String) => $"CONVERT(nvarchar(max), {column})",
            (FieldType.Bool, FieldType.String) => $"CASE {column} WHEN 1 THEN N'true' WHEN 0 THEN N'false' END",
            (FieldType.Date, FieldType.String) => $"CONVERT(nvarchar(10), {column}, 23)",
            (FieldType.DateTime, FieldType.String) =>
                $"CONVERT(nvarchar(23), CAST(SWITCHOFFSET({column}, '+00:00') AS datetime2(3)), 121)",
            _ => throw new NotSupportedException(
                $"no automatic SQL Server conversion expression from {Conversions.TypeName(old.Type)} to {Conversions.TypeName(@new.Type)}"),
        };
    }
}
