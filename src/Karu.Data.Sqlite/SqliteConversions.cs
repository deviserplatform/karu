using Karu.Data.Migrations;
using Karu.Data.Schema;
using Karu.Metamodel;

namespace Karu.Data.Sqlite;

/// <summary>The copy expressions of the SQLite table rebuild (add-alter-migrations D7). Each expression reads the old
/// column of the row being copied and keeps NULL as NULL. Which conversions are automatic is decided by
/// <see cref="Conversions.Classify"/> only; this class renders the decision.</summary>
public static class SqliteConversions
{
    /// <summary>The SELECT expression that fills the new column of <paramref name="change"/> from the old column.</summary>
    public static string Copy(EntityDef entity, AlterColumn change)
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(change);
        var x = Quote(change.Old.Column);
        var expr = change.Conversion.Kind switch
        {
            ConversionKind.Same => x,
            ConversionKind.Cast => Cast(change.Old, change.Field, x),
            ConversionKind.Review =>
                $"{ReviewPlaceholder.Name}('{entity.QualifiedName}.{change.Field.Name}: {change.Conversion.Reason}', {x})",
            _ => throw new NotSupportedException(change.Conversion.Kind.ToString()),
        };
        return change.Conversion.FillNullsWith is { } v ? $"COALESCE({expr}, {Literal(v)})" : expr;
    }

    /// <summary>The SELECT expression that fills an added column in existing rows.</summary>
    public static string Fill(EntityDef entity, AddColumn add)
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(add);
        return add.Fill switch
        {
            FillNull => "NULL",
            FillValue v => Literal(v.EnumValue),
            FillReview r => $"{ReviewPlaceholder.Name}('{entity.QualifiedName}.{add.Field.Name}: {r.Reason}')",
            _ => throw new NotSupportedException(add.Fill.GetType().Name),
        };
    }

    /// <summary>Automatic conversions. Cast to the same storage (decimal widening, date/dateTime to string) copies the
    /// value as it is: dates and datetimes are already stored as their fixed-width text.</summary>
    private static string Cast(FieldDef old, FieldDef @new, string x) => (old.Type, @new.Type) switch
    {
        (FieldType.Int, FieldType.Decimal) => $"CAST({x} AS REAL)",
        (FieldType.Int, FieldType.String) => $"CAST({x} AS TEXT)",
        (FieldType.Bool, FieldType.String) => $"CASE {x} WHEN 1 THEN 'true' WHEN 0 THEN 'false' END",
        // printf turns NULL into 0.00, hence the explicit NULL arm (D11).
        (FieldType.Decimal, FieldType.String) => $"CASE WHEN {x} IS NULL THEN NULL ELSE printf('%.{old.Scale}f', {x}) END",
        _ => x,
    };

    private static string Literal(string value) => "'" + value.Replace("'", "''") + "'";

    internal static string Quote(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";
}
