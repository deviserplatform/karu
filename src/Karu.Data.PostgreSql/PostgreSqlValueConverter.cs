using Karu.Data.Dialect;
using Karu.Data.Records;
using Karu.Metamodel;
using static Karu.Data.Dialect.StorageValues;

namespace Karu.Data.PostgreSql;

/// <summary>
/// Converts between field values and PostgreSQL storage (design D3): id/ref bigint as long, int integer as int, decimal
/// numeric as decimal, uuid keys (and references to them) as Guid read back as lowercase text, string keys as text, bool boolean, string/enum text, date as DateOnly, datetime timestamptz as a DateTimeOffset at
/// offset 0 (never DateTime, so a process-wide Dapper DateTime handler cannot rewrite it).
/// </summary>
public sealed class PostgreSqlValueConverter : IValueConverter
{
    /// <summary>Query decimal thresholds keep their parsed precision, bound as numeric, and int thresholds stay Int64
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
                FieldType.DateTime => ToStoredDateTime(field.PhysicalType, ToDateTimeUtc(value)),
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
                    stored is string key ? (field.FixedLength ? key.TrimEnd(' ') : key) : throw Unexpected(stored),
                FieldType.Id or FieldType.Ref => stored switch { long l => l, int i => (long)i, short sh => (long)sh, _ => throw Unexpected(stored) },
                FieldType.Int => stored switch { int i => i, short sh => (int)sh, long l => checked((int)l), _ => throw Unexpected(stored) },
                FieldType.Decimal => stored is decimal d ? AtScale(d, field.Scale) : throw Unexpected(stored),
                FieldType.Bool => stored is bool b ? b : throw Unexpected(stored),
                FieldType.String => stored is string text ? (field.FixedLength ? text.TrimEnd(' ') : text) : throw Unexpected(stored),
                FieldType.Enum => stored is string s && field.EnumValues.Contains(s) ? s : throw Unexpected(stored),
                FieldType.Date => stored switch
                {
                    DateOnly d => d,
                    DateTime dt => DateOnly.FromDateTime(dt), // Npgsql 10 returns DateOnly; DateTime when read with GetDateTime or older type mapping
                    _ => throw Unexpected(stored),
                },
                FieldType.DateTime => stored switch
                {
                    DateTime { Kind: DateTimeKind.Utc } dt => dt,
                    // A declared `timestamp` column holds UTC wall time (design D1 item 9); Npgsql reads it as Unspecified.
                    DateTime { Kind: DateTimeKind.Unspecified } dt when IsTimestamp(field.PhysicalType) => DateTime.SpecifyKind(dt, DateTimeKind.Utc),
                    DateTimeOffset dto => dto.UtcDateTime,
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
        SoftDeleteKind.Timestamp => ToStoredDateTime(entity.SoftDelete.PhysicalType, utcNow.Kind == DateTimeKind.Utc ? utcNow : utcNow.ToUniversalTime()),
        SoftDeleteKind.Flag => true,
        SoftDeleteKind.None => throw new InvalidOperationException($"{entity.Name} has no soft delete."),
        _ => throw new NotSupportedException(entity.SoftDelete.Kind.ToString()),
    };

    private static bool IsTimestamp(string? physicalType) =>
        physicalType is not null && physicalType.Trim().Equals("timestamp", StringComparison.OrdinalIgnoreCase);

    /// <summary><c>timestamp without time zone</c>: UTC wall time with Kind Unspecified, so Npgsql binds it as such; else a
    /// <see cref="DateTimeOffset"/> at offset 0 for <c>timestamptz</c>.</summary>
    private static object ToStoredDateTime(string? physicalType, DateTime utc) =>
        IsTimestamp(physicalType) ? DateTime.SpecifyKind(utc, DateTimeKind.Unspecified) : (object)new DateTimeOffset(utc, TimeSpan.Zero);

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
