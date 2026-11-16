using System.Globalization;
using Karu.Data.Dialect;
using Karu.Metamodel;

namespace Karu.Data.Query.SqlQueries;

/// <summary>
/// Converts one raw result value of a sql query to its declared column type (design D10, D16): the same CLR types for
/// both providers, whatever the database returned (COUNT as bigint or integer, AVG as numeric or double, 0/1 for bool).
/// </summary>
public static class SqlValues
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>
    /// Null stays null. Int returns <c>int</c> (from any integral value or a decimal/double without fraction within int
    /// range), Decimal a <c>decimal</c> at the column's scale (a double or decimal is rounded, midpoint away from zero),
    /// Bool a <c>bool</c> (from bool or 0/1), String a <c>string</c>, Date a <c>DateOnly</c> and DateTime a UTC
    /// <c>DateTime</c> (both through <paramref name="values"/>.FromDb).
    /// </summary>
    /// <exception cref="ValueConversionException">The value does not fit the column; the message names the column.</exception>
    public static object? Convert(SqlColumnDef column, object? raw, IValueConverter values)
    {
        if (raw is null or DBNull) return null;
        try
        {
            return column.Field.Type switch
            {
                FieldType.Int => ToInt(raw),
                FieldType.Decimal => ToDecimal(raw, column.Field.Scale),
                FieldType.Bool => ToBool(raw),
                FieldType.String => raw as string ?? throw new InvalidCastException("expected text"),
                FieldType.Date or FieldType.DateTime => values.FromDb(column.Field, raw),
                _ => throw new NotSupportedException($"A {column.Field.Type} column is not supported."),
            };
        }
        catch (Exception ex) when (ex is InvalidCastException or OverflowException or FormatException or ValueConversionException)
        {
            throw new ValueConversionException(
                $"Column '{column.Name}' is declared {column.Field.Type}, but the query returned {Describe(raw)}: {ex.Message}", ex);
        }
    }

    private static string Describe(object raw) => $"'{System.Convert.ToString(raw, Inv)}' ({raw.GetType().Name})";

    private static int ToInt(object raw) => raw switch
    {
        int i => i,
        long l => checked((int)l),
        short s => s,
        byte b => b,
        sbyte sb => sb,
        ushort us => us,
        uint ui => checked((int)ui),
        ulong ul => checked((int)ul),
        decimal d when d == decimal.Truncate(d) => checked((int)d),
        double d when double.IsFinite(d) && d == Math.Truncate(d) => checked((int)d),
        float f when float.IsFinite(f) && f == MathF.Truncate(f) => checked((int)f),
        _ => throw new InvalidCastException("expected a whole number within the int range"),
    };

    private static decimal ToDecimal(object raw, int scale)
    {
        var value = raw switch
        {
            decimal d => d,
            int or long or short or byte or sbyte or ushort or uint => System.Convert.ToDecimal(raw, Inv),
            ulong ul => checked((decimal)ul),
            // "R" is the shortest exact round-trip text, so 0.1 stays 0.1 (a plain cast keeps 15 digits).
            double d when double.IsFinite(d) => decimal.Parse(d.ToString("R", Inv), NumberStyles.Float, Inv),
            float f when float.IsFinite(f) => decimal.Parse(f.ToString("R", Inv), NumberStyles.Float, Inv),
            _ => throw new InvalidCastException("expected a number"),
        };
        return StorageValues.AtScale(Math.Round(value, scale, MidpointRounding.AwayFromZero), scale);
    }

    private static bool ToBool(object raw) => raw switch
    {
        bool b => b,
        long l when l is 0 or 1 => l == 1,
        int i when i is 0 or 1 => i == 1,
        short s when s is 0 or 1 => s == 1,
        byte b when b is 0 or 1 => b == 1,
        _ => throw new InvalidCastException("expected a boolean or 0 or 1"),
    };
}
