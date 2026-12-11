using System.Globalization;
using Karu.Data.Dialect;
using Karu.Metamodel;
using Karu.Model.Scenarios;

namespace Karu.Scenarios;

/// <summary>Preserves YAML scalar identity before applying the provider's storage conversions.</summary>
public static class ScenarioValues
{
    public static object? Stored(IValueConverter converter, FieldDef field, ScenarioValue value)
    {
        if (value is not ScenarioScalar scalar) throw new FormatException("Expected a scalar storage value.");
        if (scalar.Kind == ScenarioScalarKind.Null) return null;
        if (!Compatible(field, scalar)) throw new FormatException("The YAML scalar type does not match the storage field.");
        object literal = scalar.Kind switch
        {
            ScenarioScalarKind.Boolean => bool.Parse(scalar.Text),
            ScenarioScalarKind.Integer => long.Parse(scalar.Text, CultureInfo.InvariantCulture),
            ScenarioScalarKind.Number => decimal.Parse(scalar.Text, NumberStyles.Float, CultureInfo.InvariantCulture),
            _ => scalar.Text
        };
        if (field.Type == FieldType.Decimal && literal is string text)
            literal = decimal.Parse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, CultureInfo.InvariantCulture);
        if (field.Type == FieldType.Int) _ = checked((int)StorageValues.ToLong(literal));
        return converter.ToDb(field, literal);
    }

    public static bool Compatible(FieldDef field, ScenarioScalar value) => field.Type switch
    {
        FieldType.String or FieldType.Enum or FieldType.Date or FieldType.DateTime => value.Kind == ScenarioScalarKind.String,
        FieldType.Int => value.Kind == ScenarioScalarKind.Integer,
        FieldType.Decimal => value.Kind is ScenarioScalarKind.String or ScenarioScalarKind.Integer or ScenarioScalarKind.Number,
        FieldType.Bool => value.Kind == ScenarioScalarKind.Boolean,
        // A key: a number for an integer key, text for a uuid or string key (the JSON rule of add-record-keys D3).
        FieldType.Id => value.Kind == (field.KeyType == KeyType.Int ? ScenarioScalarKind.Integer : ScenarioScalarKind.String),
        _ => false
    };

    public static bool Matches(IValueConverter converter, FieldDef field, ScenarioValue expected, object? stored)
    {
        try { return Equals(converter.FromDb(field, Stored(converter, field, expected)), converter.FromDb(field, stored)); }
        catch (Exception e) when (e is FormatException or OverflowException or ValueConversionException) { return false; }
    }
}
