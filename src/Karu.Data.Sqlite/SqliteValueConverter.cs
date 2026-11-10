using System.Globalization;
using Karu.Data.Dialect;
using Karu.Metamodel;
using static Karu.Data.Dialect.StorageValues;

namespace Karu.Data.Sqlite;

/// <summary>
/// Converts between field values and SQLite storage (design §6): id/int/ref INTEGER, decimal REAL (bound as double),
/// bool 0/1, string/enum TEXT, date 'yyyy-MM-dd', datetime fixed-width UTC text.
/// </summary>
public sealed class SqliteValueConverter : IValueConverter
{
    public const string DateFormat = StorageValues.DateFormat;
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
                // Only parts reach storage (add-children-and-value-objects design D3).
                FieldType.Value => throw new NotSupportedException("value fields are stored as their parts"),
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
                // Only parts reach storage (add-children-and-value-objects design D3).
                FieldType.Value => throw new NotSupportedException("value fields are stored as their parts"),
                _ => throw new NotSupportedException(field.Type.ToString()),
            };
        }
        catch (Exception ex) when (ex is not ValueConversionException and not NotSupportedException)
        {
            throw new ValueConversionException($"Cannot convert '{stored}' ({stored.GetType().Name}) of '{field.Name}' to {field.Type}", ex);
        }
    }

    private static ValueConversionException Unexpected(object stored) =>
        new($"unexpected storage value '{stored}' of type {stored.GetType().Name}");
}
