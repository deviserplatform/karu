using Karu.Metamodel;
using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

/// <summary>Per-field rules that depend on the field type or on the dialect.</summary>
static class FieldRules
{
    /// <summary>Keys that apply to typed fields only; a reference field may declare ref and required.</summary>
    static readonly string[] TypedOnly = ["unique", "min", "max", "values", "precision", "scale"];

    /// <summary>The metamodel type of a YAML type name, or null for an unknown name.</summary>
    public static FieldType? TypeOf(string type) => type switch
    {
        "string" => FieldType.String,
        "int" => FieldType.Int,
        "decimal" => FieldType.Decimal,
        "bool" => FieldType.Bool,
        "date" => FieldType.Date,
        "datetime" => FieldType.DateTime,
        "enum" => FieldType.Enum,
        _ => null,
    };

    /// <param name="limits">The limits of every declared dialect, strictest first; the first one exceeded is reported.</param>
    public static void Check(YScalar nameKey, YMap field, IReadOnlyList<DialectLimits> limits, List<Diagnostic> diags)
    {
        // A snapshot is checked by the snapshot rules, and its type and constraints at its source.
        if (SnapshotRules.IsSnapshot(field)) return;
        var typeKey = field.KeyOf("type");
        var refKey = field.KeyOf("ref");
        var valueKey = field.KeyOf("value");
        var declarations = (typeKey != null ? 1 : 0) + (refKey != null ? 1 : 0) + (valueKey != null ? 1 : 0);
        if (declarations != 1)
        {
            diags.Add(Diagnostic.Error(typeKey ?? refKey ?? valueKey ?? nameKey, Codes.TypeOrRef,
                $"field '{nameKey.Value}' needs exactly one of type, ref or value"));
            // A reference that also names a type still gets the reference checks below.
            if (declarations != 2 || refKey == null || valueKey != null) return;
        }
        if (valueKey != null)
        {
            foreach (var k in new[] { "unique", "computed", "stored" })
                if (field.KeyOf(k) is { } key)
                    diags.Add(Diagnostic.Error(key, Codes.ValueFieldMisuse, k == "unique"
                        ? $"'{nameKey.Value}' is a value field; cannot be unique"
                        : $"'{nameKey.Value}' is a value field; '{k}' applies to scalar fields only"));
            foreach (var k in new[] { "min", "max", "values", "precision", "scale", "default" })
                if (field.KeyOf(k) is { } key)
                    diags.Add(Diagnostic.Error(key, Codes.ValueFieldMisuse,
                        $"'{nameKey.Value}' is a value field; only required and renamedFrom apply, and '{k}' belongs on the parts of the value object"));
            return;
        }
        if (refKey != null)
        {
            foreach (var k in TypedOnly)
                if (field.KeyOf(k) is { } key)
                    diags.Add(Diagnostic.Error(key, Codes.NotForReference,
                        $"'{k}' does not apply to reference fields; remove '{k}' from '{nameKey.Value}'"));
            if (field.KeyOf("default") is { } refDefault)
                diags.Add(Diagnostic.Error(refDefault, Codes.DefaultValue,
                    $"'default' applies to enum fields only for now, but '{nameKey.Value}' is a reference; remove 'default'"));
            return;
        }

        // An unreadable type has already been reported by the schema check.
        if (field["type"] is not YScalar { } typeNode) return;
        var type = typeNode.Value;
        if (TypeOf(type) == null) return;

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
            {
                foreach (var v in values.Items.OfType<YScalar>())
                    NameRules.CheckEnumValue(v, diags);
                CheckDefault(nameKey, field["default"] as YScalar, values, diags);
            }
        }
        else if (field.KeyOf("default") is { } defaultKey)
            diags.Add(Diagnostic.Error(defaultKey, Codes.DefaultValue,
                $"'default' applies to enum fields only for now, but '{nameKey.Value}' is of type {type}; remove 'default'"));

        CheckUniqueSize(nameKey, field, type, limits, diags);

        if (type == "decimal")
        {
            var precisionNode = field["precision"] as YScalar;
            var scaleNode = field["scale"] as YScalar;
            var precision = ReadInt(precisionNode) ?? Karu.Metamodel.FieldDef.DefaultPrecision;
            if (scaleNode != null && ReadInt(scaleNode) is { } scale && scale > precision)
                diags.Add(Diagnostic.Error(scaleNode, Codes.ScaleExceedsPrecision,
                    $"scale {scale} is larger than precision {precision}; scale must be between 0 and the precision"));
            if (precisionNode != null && ReadInt(precisionNode) is { } p
                && limits.FirstOrDefault(l => p > l.MaxDecimalPrecision) is { } exceeded)
                diags.Add(Diagnostic.Error(precisionNode, Codes.PrecisionAboveDialect,
                    $"{exceeded.Dialect} supports decimal precision up to {exceeded.MaxDecimalPrecision}, but '{nameKey.Value}' asks for {p}"));
        }
    }

    /// <summary>The declared dialect with the smallest index key limit, or null when no declared dialect sets one.</summary>
    internal static DialectLimits? StrictestIndexKey(IReadOnlyList<DialectLimits> limits) =>
        limits.Where(l => l.MaxIndexKeyBytes != null).OrderBy(l => l.MaxIndexKeyBytes).FirstOrDefault();

    /// <summary>KARU728 for a unique string whose index key could pass the dialect's limit (a string is stored two bytes per
    /// character; no <c>max</c> is the unbounded type) and for a unique enum (its column has no size to index).</summary>
    static void CheckUniqueSize(YScalar nameKey, YMap field, string type, IReadOnlyList<DialectLimits> limits, List<Diagnostic> diags)
    {
        if (type is not ("string" or "enum") || field["unique"] is not YScalar unique || YamlTreeLoader.ScalarToJson(unique).Value is not true) return;
        if (StrictestIndexKey(limits) is not { MaxIndexKeyBytes: { } bytes } limit) return;
        var maxChars = bytes / 2;
        if (type == "enum")
            diags.Add(Diagnostic.Error(nameKey, Codes.KeySizeAboveDialect,
                $"'{nameKey.Value}' is a unique enum; {limit.Dialect} cannot index an nvarchar(max) column. Use a string field with max {maxChars} or less"));
        else if (field["max"] is not YScalar maxNode || ReadInt(maxNode) is not { } max || max > maxChars)
            diags.Add(Diagnostic.Error(nameKey, Codes.KeySizeAboveDialect,
                $"unique string '{nameKey.Value}' needs max {maxChars} or less on {limit.Dialect} (an index key holds at most {bytes:N0} bytes)"));
    }

    /// <summary>KARU312: an enum field's <c>default</c> must be one of its values (a non-text default has already
    /// been reported by the schema check).</summary>
    static void CheckDefault(YScalar nameKey, YScalar? value, YSeq values, List<Diagnostic> diags)
    {
        if (value == null || YamlTreeLoader.ScalarToJson(value).Type != Newtonsoft.Json.Linq.JTokenType.String) return;
        var names = values.Items.OfType<YScalar>().Select(v => v.Value).ToList();
        if (names.Contains(value.Value)) return;
        var s = ReferenceRules.Suggest(value.Value, names);
        diags.Add(Diagnostic.Error(value, Codes.DefaultValue,
            $"the default '{value.Value}' of '{nameKey.Value}' is not one of its values: {string.Join(", ", names)}" +
            (s != null ? $"; did you mean '{s}'?" : "")));
    }

    static int? ReadInt(YScalar? s) =>
        s != null && s.IsPlain && int.TryParse(s.Value, System.Globalization.NumberStyles.AllowLeadingSign,
            System.Globalization.CultureInfo.InvariantCulture, out var i) ? i : null;
}
