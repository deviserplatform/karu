using Karu.Metamodel;
using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model;

/// <summary>The outcome of building: either a metamodel (no errors) or only diagnostics.</summary>
public sealed record BuildResult(AppModel? Model, IReadOnlyList<Diagnostic> Diagnostics)
{
    public bool HasErrors => Diagnostics.Any(d => d.Severity == Severity.Error);
}

/// <summary>Turns a loaded, valid model into the immutable metamodel. Never builds a partial metamodel.</summary>
public static class MetamodelBuilder
{
    /// <summary>Loads <paramref name="folder"/> and builds the metamodel when loading reported no errors.</summary>
    public static BuildResult Build(string folder, DialectLimits? limits = null) => Build(ModelLoader.Load(folder, limits));

    public static BuildResult Build(LoadedModel loaded)
    {
        var diagnostics = loaded.Diagnostics.ToArray();
        if (loaded.HasErrors) return new BuildResult(null, diagnostics);
        return new BuildResult(BuildModel(loaded), diagnostics);
    }

    static AppModel BuildModel(LoadedModel loaded)
    {
        var manifest = (YMap)loaded.Manifest!.Root!;
        var name = Text(manifest["name"]);
        var label = manifest["label"] is YScalar l ? l.Value : name;

        var features = new List<FeatureDef>();
        foreach (var f in loaded.Features)
        {
            var entities = new List<EntityDef>();
            if (f.App!.Root is YMap root && root["entities"] is YMap map)
                foreach (var (key, node) in map.Entries)
                    entities.Add(BuildEntity(f.Folder, key.Value, (YMap)((YMap)node)["fields"]!));
            features.Add(new FeatureDef(f.Folder, Naming.PascalCase(f.Folder), entities));
        }

        var def = (YMap)((YMap)loaded.Datasources!.Root!)["default"]!;
        return new AppModel(name, label, features, new DataSourceDef("default", Text(def["dialect"]), Text(def["file"])));
    }

    static EntityDef BuildEntity(string feature, string entity, YMap fields)
    {
        var defs = new List<FieldDef>();
        foreach (var (key, node) in fields.Entries)
            defs.Add(BuildField(feature, entity, key.Value, (YMap)node));
        return new EntityDef(feature, entity, defs);
    }

    static FieldDef BuildField(string feature, string entity, string name, YMap f)
    {
        var type = Text(f["type"]) switch
        {
            "string" => FieldType.String,
            "int" => FieldType.Int,
            "decimal" => FieldType.Decimal,
            "bool" => FieldType.Bool,
            "date" => FieldType.Date,
            "datetime" => FieldType.DateTime,
            "enum" => FieldType.Enum,
            var other => throw new InvalidOperationException($"Unvalidated field type '{other}'")
        };
        var values = (f["values"] as YSeq)?.Items.OfType<YScalar>().Select(v => v.Value).ToArray() ?? [];
        return new FieldDef(
            name, type, Naming.Column(name), Label.ForField(feature, entity, name),
            required: Bool(f["required"]), unique: Bool(f["unique"]),
            min: Number(f["min"]), max: Number(f["max"]),
            enumValues: values,
            enumLabels: values.Select(v => Label.ForEnumValue(feature, entity, name, v)).ToArray(),
            precision: (int?)Number(f["precision"]) ?? FieldDef.DefaultPrecision,
            scale: (int?)Number(f["scale"]) ?? FieldDef.DefaultScale);
    }

    static string Text(YNode? n) => ((YScalar)n!).Value;

    static bool Bool(YNode? n) => n is YScalar s && YamlTreeLoader.ScalarToJson(s).Value is true;

    static decimal? Number(YNode? n) =>
        n is YScalar s ? decimal.Parse(s.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture) : null;
}
