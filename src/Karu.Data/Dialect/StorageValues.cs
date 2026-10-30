using System.Globalization;
using Karu.Metamodel;

namespace Karu.Data.Dialect;

/// <summary>
/// Dialect-free value rules shared by the providers' value converters (design D2): decimal checks and scale, and the
/// coercion of input values to the CLR type of a field. Each method throws <see cref="FormatException"/>,
/// <see cref="InvalidCastException"/> or <see cref="OverflowException"/>; converters wrap them in
/// <see cref="ValueConversionException"/>.
/// </summary>
public static class StorageValues
{
    /// <summary>The ISO date format a <c>date</c> string input must use.</summary>
    public const string DateFormat = "yyyy-MM-dd";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Rejects, never rounds, values with more decimals than the scale or more integer digits than precision - scale.</summary>
    public static decimal CheckDecimal(FieldDef field, decimal value)
    {
        if (Math.Round(value, field.Scale, MidpointRounding.ToEven) != value)
            throw new FormatException($"more than {field.Scale} decimal places");
        var limit = Pow10(field.Precision - field.Scale);
        if (Math.Abs(value) >= limit)
            throw new FormatException($"more than {field.Precision - field.Scale} integer digits");
        return value;
    }

    /// <summary>Rounds to the scale and keeps trailing zeros, so 150 reads as 150.00.</summary>
    public static decimal AtScale(decimal value, int scale) =>
        Math.Round(value, scale, MidpointRounding.ToEven) + new decimal(0, 0, 0, false, (byte)scale);

    public static long ToLong(object value) => value switch
    {
        long l => l, int i => i, short s => s,
        string s => long.Parse(s, NumberStyles.Integer, Inv),
        _ => throw new InvalidCastException($"expected an integer, got {value.GetType().Name}"),
    };

    public static decimal ToDecimal(object value) => value switch
    {
        decimal d => d, int i => i, long l => l,
        double d => decimal.Parse(d.ToString("R", Inv), NumberStyles.Float, Inv),
        string s => decimal.Parse(s, NumberStyles.Number, Inv),
        _ => throw new InvalidCastException($"expected a number, got {value.GetType().Name}"),
    };

    public static bool ToBool(object value) => value switch
    {
        bool b => b,
        "true" => true, "false" => false,
        _ => throw new InvalidCastException("expected true or false"),
    };

    public static string ToEnum(FieldDef field, object value)
    {
        var s = value as string ?? throw new InvalidCastException("expected an enum name");
        if (!field.EnumValues.Contains(s, StringComparer.Ordinal))
            throw new FormatException($"'{s}' is not one of [{string.Join(", ", field.EnumValues)}]");
        return s;
    }

    public static DateOnly ToDate(object value) => value switch
    {
        DateOnly d => d,
        DateTime dt => DateOnly.FromDateTime(dt),
        string s => DateOnly.ParseExact(s, DateFormat, Inv),
        _ => throw new InvalidCastException("expected a date"),
    };

    public static DateTime ToDateTimeUtc(object value) => value switch
    {
        DateTime { Kind: DateTimeKind.Unspecified } => throw new FormatException("DateTime without Kind is ambiguous"),
        DateTime dt => dt.ToUniversalTime(),
        DateTimeOffset dto => dto.UtcDateTime,
        string s => DateTimeOffset.Parse(s, Inv, DateTimeStyles.AssumeUniversal).UtcDateTime,
        _ => throw new InvalidCastException("expected a date-time"),
    };

    private static decimal Pow10(int n)
    {
        var r = 1m;
        for (var i = 0; i < n; i++) r *= 10m;
        return r;
    }
}
