using Karu.Metamodel;
using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

/// <summary>Per-field rules that depend on the field type or on the dialect.</summary>
static class FieldRules
{
    public static void Check(YScalar nameKey, YMap field, DialectLimits limits, List<Diagnostic> diags)
    {
        // An unreadable type has already been reported by the schema check.
        if (field["type"] is not YScalar { } typeNode) return;
        var type = typeNode.Value;
        if (type is not ("string" or "int" or "decimal" or "bool" or "date" or "datetime" or "enum")) return;

        if (type != "decimal")
        {
            foreach (var k in new[] { "precision", "scale" })
                if (field.KeyOf(k) is { } key)
                    diags.Add(Diagnostic.Error(key, Codes.DecimalOnly,
                        $"'{k}' applies to decimal fields only, but '{nameKey.Value}' is of type {type}; remove '{k}'"));
        }

        if (type == "enum")
        {
            var values = field["values"] as YSeq;
            if (values == null || (values.Items.Count == 0 && field.KeyOf("values") == null))
                diags.Add(Diagnostic.Error(nameKey, Codes.EnumNeedsValues,
                    $"an enum field needs 'values', e.g. values: [Draft, Published]; add them to '{nameKey.Value}'"));
            else
                foreach (var v in values.Items.OfType<YScalar>())
                    NameRules.CheckEnumValue(v, diags);
        }

        if (type == "decimal")
        {
            var precisionNode = field["precision"] as YScalar;
            var scaleNode = field["scale"] as YScalar;
            var precision = ReadInt(precisionNode) ?? Karu.Metamodel.FieldDef.DefaultPrecision;
            if (scaleNode != null && ReadInt(scaleNode) is { } scale && scale > precision)
                diags.Add(Diagnostic.Error(scaleNode, Codes.ScaleExceedsPrecision,
                    $"scale {scale} is larger than precision {precision}; scale must be between 0 and the precision"));
            if (precisionNode != null && ReadInt(precisionNode) is { } p && p > limits.MaxDecimalPrecision)
                diags.Add(Diagnostic.Error(precisionNode, Codes.PrecisionAboveDialect,
                    $"{limits.Dialect} supports decimal precision up to {limits.MaxDecimalPrecision}, but '{nameKey.Value}' asks for {p}"));
        }
    }

    static int? ReadInt(YScalar? s) =>
        s != null && s.IsPlain && int.TryParse(s.Value, System.Globalization.NumberStyles.AllowLeadingSign,
            System.Globalization.CultureInfo.InvariantCulture, out var i) ? i : null;
}
