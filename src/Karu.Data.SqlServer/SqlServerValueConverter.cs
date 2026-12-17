using Karu.Data.Dialect;
using Karu.Data.Records;
using Karu.Metamodel;
using static Karu.Data.Dialect.StorageValues;

namespace Karu.Data.SqlServer;

/// <summary>
/// Converts between field values and SQL Server storage (design D7): id/ref bigint as long, int as int, decimal as decimal,
/// uuid keys (and references to them) as <see cref="Guid"/> read back as lowercase text (never converted in SQL, which would
/// give upper case), string keys as text, bool bit, string/enum nvarchar, date as <see cref="DateOnly"/>, datetime
/// datetimeoffset(3) as a <see cref="DateTimeOffset"/> at offset 0 (never a bare <see cref="DateTime"/>, which binds as
/// <c>datetime</c> and loses precision).
/// </summary>
public sealed class SqlServerValueConverter : IValueConverter
{
    /// <summary>Query decimal thresholds keep their parsed precision, bound as decimal, and int thresholds stay Int64
    /// (a stored int is Int32, but a comparison threshold may be any signed Int64); stored values still use ToDb.</summary>
    public object? ToQueryParameter(FieldDef field, object? value) => value switch
    {
        decimal number when field.Type == FieldType.Decimal => number,
        long number when field.Type == FieldType.Int => number,
        _ => ToDb(field, value),
    };

    public object? ToDb(FieldDef field, object? value)
    {
        if (value is null or DBNull) return null;
        try
        {
            return field.Type switch
            {
                FieldType.Id or FieldType.Ref when KeyValues.KeyTypeOf(field) is KeyType.Uuid => ToUuid(value),
                FieldType.Id or FieldType.Ref when KeyValues.KeyTypeOf(field) is KeyType.String => ToKeyString(value),
                FieldType.Id or FieldType.Ref => ToLong(value),
                FieldType.Int => checked((int)ToLong(value)),
                FieldType.Decimal => CheckDecimal(field, ToDecimal(value)),
                FieldType.Bool => ToBool(value),
                FieldType.String => value as string ?? throw new InvalidCastException("expected a string"),
                FieldType.Enum => ToEnum(field, value),
                FieldType.Date => ToDate(value),
                FieldType.DateTime => new DateTimeOffset(ToDateTimeUtc(value), TimeSpan.Zero),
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
                FieldType.Id or FieldType.Ref when KeyValues.KeyTypeOf(field) is KeyType.Uuid => FromStoredUuid(stored),
                FieldType.Id or FieldType.Ref when KeyValues.KeyTypeOf(field) is KeyType.String =>
                    stored is string key ? key : throw Unexpected(stored),
                FieldType.Id or FieldType.Ref => stored switch { long l => l, int i => (long)i, short sh => (long)sh, _ => throw Unexpected(stored) },
                FieldType.Int => stored switch { int i => i, short sh => (int)sh, long l => checked((int)l), _ => throw Unexpected(stored) },
                FieldType.Decimal => stored is decimal d ? AtScale(d, field.Scale) : throw Unexpected(stored),
                FieldType.Bool => stored is bool b ? b : throw Unexpected(stored),
                FieldType.String => stored is string text ? text : throw Unexpected(stored),
                FieldType.Enum => stored is string s && field.EnumValues.Contains(s) ? s : throw Unexpected(stored),
                FieldType.Date => stored switch
                {
                    DateOnly d => d,
                    DateTime dt => DateOnly.FromDateTime(dt), // a dynamic row holds a date as DateTime, Kind Unspecified
                    _ => throw Unexpected(stored),
                },
                FieldType.DateTime => stored switch
                {
                    DateTimeOffset dto => dto.UtcDateTime,
                    DateTime { Kind: DateTimeKind.Utc } dt => dt,
                    _ => throw Unexpected(stored),
                },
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

    public object ToSoftDeleteDb(EntityDef entity, DateTime utcNow) => entity.SoftDelete.Kind switch
    {
        SoftDeleteKind.Platform => ToDb(entity.DeletedAt, utcNow)!,
        SoftDeleteKind.Timestamp => new DateTimeOffset(utcNow.Kind == DateTimeKind.Utc ? utcNow : utcNow.ToUniversalTime(), TimeSpan.Zero),
        SoftDeleteKind.Flag => true,
        SoftDeleteKind.None => throw new InvalidOperationException($"{entity.Name} has no soft delete."),
        _ => throw new NotSupportedException(entity.SoftDelete.Kind.ToString()),
    };

    /// <summary>String to String, Int/Ref/Id to Int64, Decimal to Decimal, Bool to Boolean, Date to Date, DateTime to
    /// DateTimeOffset.</summary>
    public System.Data.DbType ParameterType(FieldType type) => type switch
    {
        FieldType.String => System.Data.DbType.String,
        FieldType.Id or FieldType.Int or FieldType.Ref => System.Data.DbType.Int64,
        FieldType.Decimal => System.Data.DbType.Decimal,
        FieldType.Bool => System.Data.DbType.Boolean,
        FieldType.Date => System.Data.DbType.Date,
        FieldType.DateTime => System.Data.DbType.DateTimeOffset,
        _ => throw new NotSupportedException($"A {type} field is not a parameter type."),
    };

    private static ValueConversionException Unexpected(object stored) =>
        new($"unexpected storage value '{stored}' of type {stored.GetType().Name}");
}
