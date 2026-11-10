using Karu.Metamodel;

namespace Karu.Data.Schema;

/// <summary>The conversion table of add-alter-migrations D4: the only place that decides automatic versus review, so
/// the diff and every dialect agree. Type names in reasons are the snapshot names (<c>int</c>, <c>decimal</c>,
/// <c>string</c>, <c>bool</c>, <c>date</c>, <c>dateTime</c>, <c>enum</c>, <c>ref</c>).</summary>
public static class Conversions
{
    /// <summary>The fill reason of a new required field without an enum default.</summary>
    public const string ValueForExistingRows = "value for existing rows";

    /// <summary>Classifies the change of a kept column from <paramref name="old"/> to <paramref name="new"/>. The
    /// <c>required</c> flag is handled beside the type: optional to required on an enum with a default sets
    /// <see cref="Conversion.FillNullsWith"/>; every other required change needs no value (NOT NULL is set or dropped
    /// by the generator, and NULL rows make the script fail).</summary>
    public static Conversion Classify(FieldDef old, FieldDef @new)
    {
        ArgumentNullException.ThrowIfNull(old);
        ArgumentNullException.ThrowIfNull(@new);
        var (kind, reason) = TypeConversion(old, @new);
        var fill = !old.Required && @new.Required && @new.Type == FieldType.Enum ? @new.Default : null;
        return new Conversion(kind, reason, fill);
    }

    /// <summary>The value of existing rows for an added column: <see cref="FillNull"/> for an optional field,
    /// <see cref="FillValue"/> for a required enum with a default, otherwise
    /// <see cref="FillReview"/>(<c>value for existing rows</c>).</summary>
    public static ColumnFill Fill(FieldDef field)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (!field.Required) return new FillNull();
        if (field.Type == FieldType.Enum && field.Default != null) return new FillValue(field.Default);
        return new FillReview(ValueForExistingRows);
    }

    /// <summary>The snapshot name of a field type (<c>dateTime</c>, <c>ref</c>, ...).</summary>
    public static string TypeName(FieldType type) =>
        char.ToLowerInvariant(type.ToString()[0]) + type.ToString()[1..];

    private static (ConversionKind Kind, string? Reason) TypeConversion(FieldDef old, FieldDef @new)
    {
        var (from, to) = (old.Type, @new.Type);
        if (from == to)
            return from switch
            {
                FieldType.Decimal => DecimalConversion(old, @new),
                FieldType.Ref => old.Target!.Table == @new.Target!.Table
                    ? (ConversionKind.Same, null)
                    : (ConversionKind.Review, $"ref {old.Target.QualifiedName} to ref {@new.Target.QualifiedName}"),
                // Snapshot columns are parts, never value fields (add-children-and-value-objects design D7).
                FieldType.Value => throw new NotSupportedException("value fields are stored as their parts"),
                _ => (ConversionKind.Same, null),
            };
        // Both stored as text on every dialect (the more specific D4 row wins over "enum → string: Cast").
        if ((from, to) is (FieldType.String, FieldType.Enum) or (FieldType.Enum, FieldType.String))
            return (ConversionKind.Same, null);
        if ((from, to) is (FieldType.Int, FieldType.Decimal))
            return (ConversionKind.Cast, null);
        if (to == FieldType.String
            && from is FieldType.Int or FieldType.Decimal or FieldType.Bool or FieldType.Date or FieldType.DateTime)
            return (ConversionKind.Cast, null);
        return (ConversionKind.Review, $"{TypeName(from)} to {TypeName(to)}");
    }

    private static (ConversionKind, string?) DecimalConversion(FieldDef old, FieldDef @new)
    {
        if (old.Precision == @new.Precision && old.Scale == @new.Scale) return (ConversionKind.Same, null);
        if (@new.Scale >= old.Scale && @new.Precision - @new.Scale >= old.Precision - old.Scale)
            return (ConversionKind.Cast, null);
        return (ConversionKind.Review, $"decimal {old.Precision},{old.Scale} to {@new.Precision},{@new.Scale}");
    }
}
