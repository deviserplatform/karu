using System.Globalization;

namespace Karu.DataAccess;

/// <summary>
/// Converts values between CLR/user input and the SQLite storage representation, by metamodel field type.
///
/// SQLite storage conventions chosen in this spike:
///   Id/Ref/Int  INTEGER        -> long (int for Int)
///   Bool        INTEGER 0/1    -> bool
///   Decimal     NUMERIC (stored as REAL) -> decimal, rounded to the field scale; bound as double (see FINDINGS)
///   String/Enum TEXT
///   Date        TEXT 'yyyy-MM-dd'
///   DateTime    TEXT 'yyyy-MM-dd HH:mm:ss.fff' (UTC, fixed width so text comparison == time comparison)
/// </summary>
public static class SqliteValueConverter
{
    public const string DateFormat = "yyyy-MM-dd";
    public const string DateTimeFormat = "yyyy-MM-dd HH:mm:ss.fff";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // ---------- into the database (parameters) ----------

    public static object ToDb(FieldDef field, object? value)
    {
        if (value is null) throw new QueryValidationException($"Null value for '{field.Name}'; use isNull");
        try
        {
            return field.Type switch
            {
                FieldType.Id or FieldType.Ref => ToLong(value),
                FieldType.Int => ToLong(value),
                FieldType.Decimal => (double)Math.Round(ToDecimal(value), field.Scale, MidpointRounding.ToEven),
                FieldType.Bool => ToBool(value) ? 1L : 0L,
                FieldType.String => value as string ?? throw new FormatException("expected a string"),
                FieldType.Enum => ToEnum(field, value),
                FieldType.Date => ToDate(value).ToString(DateFormat, Inv),
                FieldType.DateTime => ToDateTimeUtc(value).ToString(DateTimeFormat, Inv),
                _ => throw new NotSupportedException(field.Type.ToString()),
            };
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException)
        {
            throw new QueryValidationException($"Value '{value}' is not a valid {field.Type} for '{field.Name}': {ex.Message}");
        }
    }

    private static long ToLong(object v) => v switch
    {
        long l => l, int i => i, short s => s,
        string s => long.Parse(s, NumberStyles.Integer, Inv),
        _ => throw new InvalidCastException($"expected an integer, got {v.GetType().Name}"),
    };

    private static decimal ToDecimal(object v) => v switch
    {
        decimal d => d, int i => i, long l => l, double d => (decimal)d,
        string s => decimal.Parse(s, NumberStyles.Number, Inv),
        _ => throw new InvalidCastException($"expected a number, got {v.GetType().Name}"),
    };

    private static bool ToBool(object v) => v switch
    {
        bool b => b,
        "true" => true, "false" => false,
        _ => throw new InvalidCastException("expected true or false"),
    };

    private static string ToEnum(FieldDef f, object v)
    {
        var s = v as string ?? throw new InvalidCastException("expected an enum name");
        if (f.EnumValues is null || !f.EnumValues.Contains(s, StringComparer.Ordinal))
            throw new FormatException($"'{s}' is not one of [{string.Join(", ", f.EnumValues ?? [])}]");
        return s;
    }

    private static DateOnly ToDate(object v) => v switch
    {
        DateOnly d => d,
        DateTime dt => DateOnly.FromDateTime(dt),
        string s => DateOnly.ParseExact(s, DateFormat, Inv),
        _ => throw new InvalidCastException("expected a date"),
    };

    private static DateTime ToDateTimeUtc(object v) => v switch
    {
        DateTime { Kind: DateTimeKind.Unspecified } dt => throw new FormatException("DateTime without Kind is ambiguous"),
        DateTime dt => dt.ToUniversalTime(),
        DateTimeOffset dto => dto.UtcDateTime,
        string s => DateTimeOffset.Parse(s, Inv, DateTimeStyles.AssumeUniversal).UtcDateTime,
        _ => throw new InvalidCastException("expected a date-time"),
    };

    // ---------- out of the database (untyped Dapper rows) ----------

    public static object? FromDb(FieldType type, object? raw, string what, int scale = 2, IReadOnlyList<string>? enumValues = null)
    {
        if (raw is null or DBNull) return null;
        try
        {
            return type switch
            {
                FieldType.Id or FieldType.Ref => raw is long l ? l : throw Unexpected(raw),
                FieldType.Int => raw is long l ? checked((int)l) : throw Unexpected(raw),
                // SQLite hands back long for whole numbers and double otherwise (and string if someone stored text).
                FieldType.Decimal => raw switch
                {
                    long l => (decimal)l,
                    // Not (decimal)d: that cast keeps only 15 significant digits. "R" gives the shortest exact round-trip text.
                    double d => Math.Round(decimal.Parse(d.ToString("R", Inv), NumberStyles.Float, Inv), scale, MidpointRounding.ToEven),
                    string s => decimal.Parse(s, NumberStyles.Number, Inv),
                    _ => throw Unexpected(raw),
                },
                FieldType.Bool => raw switch { 0L => false, 1L => true, _ => throw Unexpected(raw) },
                FieldType.String => raw as string ?? throw Unexpected(raw),
                FieldType.Enum => raw is string s && (enumValues is null || enumValues.Contains(s))
                    ? s : throw Unexpected(raw),
                FieldType.Date => DateOnly.ParseExact((string)raw, DateFormat, Inv),
                FieldType.DateTime => DateTime.SpecifyKind(
                    DateTime.ParseExact((string)raw, [DateTimeFormat, "yyyy-MM-dd HH:mm:ss"], Inv, DateTimeStyles.None),
                    DateTimeKind.Utc),
                _ => throw new NotSupportedException(type.ToString()),
            };
        }
        catch (Exception ex)
        {
            throw new RowConversionException($"Cannot convert {what} = '{raw}' ({raw.GetType().Name}) to {type}", ex);
        }
    }

    private static RowConversionException Unexpected(object raw) =>
        new($"unexpected storage value '{raw}' of type {raw.GetType().Name}");
}
