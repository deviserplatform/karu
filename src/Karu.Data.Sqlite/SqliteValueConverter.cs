using System.Globalization;
using Karu.Data.Dialect;
using Karu.Metamodel;

namespace Karu.Data.Sqlite;

/// <summary>
/// Converts between field values and SQLite storage (design §6): id/int/ref INTEGER, decimal REAL (bound as double),
/// bool 0/1, string/enum TEXT, date 'yyyy-MM-dd', datetime fixed-width UTC text.
/// </summary>
public sealed class SqliteValueConverter : IValueConverter
{
    public const string DateFormat = "yyyy-MM-dd";
    public const string DateTimeFormat = "yyyy-MM-dd HH:mm:ss.fff";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public object? ToDb(FieldDef field, object? value)
    {
        if (value is null or DBNull) return null;
        try
        {
            return field.Type switch
            {
                FieldType.Id or FieldType.Int or FieldType.Ref => ToLong(value),
                FieldType.Decimal => (double)CheckDecimal(field, ToDecimal(value)),
                FieldType.Bool => ToBool(value) ? 1L : 0L,
                FieldType.String => value as string ?? throw new InvalidCastException("expected a string"),
                FieldType.Enum => ToEnum(field, value),
                FieldType.Date => ToDate(value).ToString(DateFormat, Inv),
                FieldType.DateTime => ToDateTimeUtc(value).ToString(DateTimeFormat, Inv),
                _ => throw new NotSupportedException(field.Type.ToString()),
            };
        }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException)
        {
            throw new ValueConversionException($"Value '{value}' is not a valid {field.Type} for '{field.Name}': {ex.Message}", ex);
        }
    }

    public object? FromDb(FieldDef field, object? stored)
    {
        if (stored is null or DBNull) return null;
        try
        {
            return field.Type switch
            {
                FieldType.Id or FieldType.Ref => stored is long l ? l : throw Unexpected(stored),
                FieldType.Int => stored is long l ? checked((int)l) : throw Unexpected(stored),
                FieldType.Decimal => stored switch
                {
                    long l => AtScale((decimal)l, field.Scale),
                    // (decimal)d keeps only 15 significant digits; "R" is the shortest exact round-trip text.
                    double d => AtScale(decimal.Parse(d.ToString("R", Inv), NumberStyles.Float, Inv), field.Scale),
                    _ => throw Unexpected(stored),
                },
                FieldType.Bool => stored switch { 0L => false, 1L => true, _ => throw Unexpected(stored) },
                FieldType.String => stored as string ?? throw Unexpected(stored),
                FieldType.Enum => stored is string s && field.EnumValues.Contains(s) ? s : throw Unexpected(stored),
                FieldType.Date => DateOnly.ParseExact((string)stored, DateFormat, Inv),
                FieldType.DateTime => DateTime.SpecifyKind(
                    DateTime.ParseExact((string)stored, [DateTimeFormat, "yyyy-MM-dd HH:mm:ss"], Inv, DateTimeStyles.None),
                    DateTimeKind.Utc),
                _ => throw new NotSupportedException(field.Type.ToString()),
            };
        }
        catch (Exception ex) when (ex is not ValueConversionException and not NotSupportedException)
        {
            throw new ValueConversionException($"Cannot convert '{stored}' ({stored.GetType().Name}) of '{field.Name}' to {field.Type}", ex);
        }
    }

    /// <summary>Rejects, never rounds, values with more decimals than the scale or more integer digits than precision - scale.</summary>
    private static decimal CheckDecimal(FieldDef field, decimal value)
    {
        if (Math.Round(value, field.Scale, MidpointRounding.ToEven) != value)
            throw new FormatException($"more than {field.Scale} decimal places");
        var limit = Pow10(field.Precision - field.Scale);
        if (Math.Abs(value) >= limit)
            throw new FormatException($"more than {field.Precision - field.Scale} integer digits");
        return value;
    }

    /// <summary>Rounds to the scale and keeps trailing zeros, so 150 reads as 150.00.</summary>
    private static decimal AtScale(decimal value, int scale) =>
        Math.Round(value, scale, MidpointRounding.ToEven) + new decimal(0, 0, 0, false, (byte)scale);

    private static decimal Pow10(int n)
    {
        var r = 1m;
        for (var i = 0; i < n; i++) r *= 10m;
        return r;
    }

    private static long ToLong(object v) => v switch
    {
        long l => l, int i => i, short s => s,
        string s => long.Parse(s, NumberStyles.Integer, Inv),
        _ => throw new InvalidCastException($"expected an integer, got {v.GetType().Name}"),
    };

    private static decimal ToDecimal(object v) => v switch
    {
        decimal d => d, int i => i, long l => l,
        double d => decimal.Parse(d.ToString("R", Inv), NumberStyles.Float, Inv),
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
        if (!f.EnumValues.Contains(s, StringComparer.Ordinal))
            throw new FormatException($"'{s}' is not one of [{string.Join(", ", f.EnumValues)}]");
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
        DateTime { Kind: DateTimeKind.Unspecified } => throw new FormatException("DateTime without Kind is ambiguous"),
        DateTime dt => dt.ToUniversalTime(),
        DateTimeOffset dto => dto.UtcDateTime,
        string s => DateTimeOffset.Parse(s, Inv, DateTimeStyles.AssumeUniversal).UtcDateTime,
        _ => throw new InvalidCastException("expected a date-time"),
    };

    private static ValueConversionException Unexpected(object stored) =>
        new($"unexpected storage value '{stored}' of type {stored.GetType().Name}");
}
