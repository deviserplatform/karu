using System.Globalization;
using Karu.Data.Schema;
using Karu.Metamodel;

namespace Karu.Data.PostgreSql;

/// <summary>The <c>USING</c> expressions of add-alter-migrations D8: automatic (<see cref="ConversionKind.Cast"/>)
/// conversions that store the same values as SQLite's (bool as <c>true</c>/<c>false</c>, decimal with the field's
/// scale, date <c>yyyy-MM-dd</c>, datetime as UTC <c>yyyy-MM-dd HH:mm:ss.fff</c>, NULL kept).</summary>
public static class PostgreSqlConversions
{
    /// <summary>The <c>USING</c> expression converting the quoted old column <paramref name="column"/> from
    /// <paramref name="old"/> to <paramref name="new"/>. Only for pairs <see cref="Conversions.Classify"/> calls
    /// <see cref="ConversionKind.Cast"/>.</summary>
    public static string Using(FieldDef old, FieldDef @new, string column)
    {
        ArgumentNullException.ThrowIfNull(old);
        ArgumentNullException.ThrowIfNull(@new);
        return (old.Type, @new.Type) switch
        {
            (FieldType.Int or FieldType.Decimal, FieldType.Decimal) =>
                string.Create(CultureInfo.InvariantCulture, $"{column}::numeric({@new.Precision},{@new.Scale})"),
            // numeric(p,s) prints exactly s digits, like SQLite's printf('%.<s>f').
            (FieldType.Int or FieldType.Decimal, FieldType.String) => $"{column}::text",
            (FieldType.Bool, FieldType.String) => $"CASE WHEN {column} THEN 'true' WHEN NOT {column} THEN 'false' END",
            (FieldType.Date, FieldType.String) => $"to_char({column}, 'YYYY-MM-DD')",
            // AT TIME ZONE 'UTC': to_char otherwise follows the session time zone.
            (FieldType.DateTime, FieldType.String) => $"to_char({column} AT TIME ZONE 'UTC', 'YYYY-MM-DD HH24:MI:SS.MS')",
            // enum/string to string stays text; Classify calls it Same, so no TYPE statement is written for it.
            (FieldType.String or FieldType.Enum, FieldType.String or FieldType.Enum) => column,
            _ => throw new NotSupportedException(
                $"no automatic PostgreSQL conversion from {Conversions.TypeName(old.Type)} to {Conversions.TypeName(@new.Type)}"),
        };
    }
}
