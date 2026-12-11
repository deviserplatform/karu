using System.Globalization;
using Karu.Data.Dialect;
using Karu.Data.Records;
using Karu.Metamodel;
using static Karu.Data.Dialect.StorageValues;

namespace Karu.Data.Sqlite;

/// <summary>
/// Converts between field values and SQLite storage (design §6): id/int/ref INTEGER, decimal REAL (bound as double),
/// bool 0/1, string/enum TEXT, uuid and string keys (and references to them) TEXT both ways (a uuid reads back lowercase), date 'yyyy-MM-dd', datetime fixed-width UTC text.
/// </summary>
public sealed class SqliteValueConverter : IValueConverter
{
    public const string DateFormat = StorageValues.DateFormat;
    public const string DateTimeFormat = "yyyy-MM-dd HH:mm:ss.fff";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Query decimal thresholds keep their parsed precision, bound as REAL; stored values still use ToDb.</summary>
    public object? ToQueryParameter(FieldDef field, object? value) =>
        field.Type == FieldType.Decimal && value is decimal number ? (double)number : ToDb(field, value);

    public object? ToDb(FieldDef field, object? value)
    {
        if (value is null or DBNull) return null;
        try
        {
            return field.Type switch
            {
                FieldType.Id or FieldType.Ref when KeyValues.KeyTypeOf(field) is KeyType.Uuid => ToUuidText(value),
                FieldType.Id or FieldType.Ref when KeyValues.KeyTypeOf(field) is KeyType.String => ToKeyString(value),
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

    public object ToSoftDeleteDb(EntityDef entity, DateTime utcNow) => entity.SoftDelete.Kind switch
    {
        SoftDeleteKind.Platform => ToDb(entity.DeletedAt, utcNow)!,
        SoftDeleteKind.Timestamp => ToDb(MappedDateTime, utcNow)!,
        SoftDeleteKind.Flag => 1L,
        SoftDeleteKind.None => throw new InvalidOperationException($"{entity.Name} has no soft delete."),
        _ => throw new NotSupportedException(entity.SoftDelete.Kind.ToString()),
    };

    private static readonly FieldDef MappedDateTime = new("deletedAt", FieldType.DateTime, "deleted_at", new Label("deletedAt", "Deleted at"));

    public object? FromDb(FieldDef field, object? stored)
    {
        if (stored is null or DBNull) return null;
        try
        {
            return field.Type switch
            {
                FieldType.Id or FieldType.Ref when KeyValues.KeyTypeOf(field) is KeyType.Uuid => FromStoredUuid(stored),
                FieldType.Id or FieldType.Ref when KeyValues.KeyTypeOf(field) is KeyType.String => stored as string ?? throw Unexpected(stored),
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

    /// <summary>String to String, Int/Ref/Id to Int64, Decimal to Double, Bool to Int64, Date and DateTime to String
    /// (their storage forms, see <see cref="ToDb"/>).</summary>
    public System.Data.DbType ParameterType(FieldType type) => type switch
    {
        FieldType.String => System.Data.DbType.String,
        FieldType.Id or FieldType.Int or FieldType.Ref => System.Data.DbType.Int64,
        FieldType.Decimal => System.Data.DbType.Double,
        FieldType.Bool => System.Data.DbType.Int64,
        FieldType.Date or FieldType.DateTime => System.Data.DbType.String,
        _ => throw new NotSupportedException($"A {type} field is not a parameter type."),
    };

    private static ValueConversionException Unexpected(object stored) =>
        new($"unexpected storage value '{stored}' of type {stored.GetType().Name}");
}
