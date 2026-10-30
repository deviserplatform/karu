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
    public static BuildResult Build(string folder, DialectLimits? limits) => Build(ModelLoader.Load(folder, limits));

    /// <summary>Loads <paramref name="folder"/> with the limits of every known dialect (default
    /// <see cref="DialectLimits.Known"/>) and builds the metamodel when loading reported no errors.</summary>
    public static BuildResult Build(string folder, IReadOnlyList<DialectLimits>? known = null) => Build(ModelLoader.Load(folder, known));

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

        // Qualifier (Catalogue) → folder (catalogue), to compute reference targets without object cycles.
        var folders = loaded.Features.ToDictionary(f => Naming.PascalCase(f.Folder), f => f.Folder);
        var built = new List<(LoadedFeature Feature, List<EntityDef> Entities)>();
        foreach (var f in loaded.Features)
        {
            var entities = new List<EntityDef>();
            if (f.App!.Root is YMap root && root["entities"] is YMap map)
                foreach (var (key, node) in map.Entries)
                    entities.Add(BuildEntity(f.Folder, key.Value, (YMap)((YMap)node)["fields"]!, folders));
            built.Add((f, entities));
        }

        var byName = built.SelectMany(b => b.Entities).ToDictionary(e => e.QualifiedName);
        var features = new List<FeatureDef>();
        foreach (var (f, entities) in built)
        {
            var queries = new List<QueryDef>();
            if (f.App!.Root is YMap root && root["queries"] is YMap map)
                foreach (var (key, node) in map.Entries)
                    queries.Add(BuildQuery(f.Folder, key.Value, (YMap)node, byName));
            features.Add(new FeatureDef(f.Folder, Naming.PascalCase(f.Folder), entities, queries));
        }

        var sources = ((YMap)loaded.Datasources!.Root!).Entries
            .Select(e => (Name: e.Key.Value, Entry: (YMap)e.Value))
            .Select(e => new DataSourceDef(e.Name, Text(e.Entry["dialect"]), OptionalText(e.Entry["file"]), OptionalText(e.Entry["connectionEnv"])))
            .ToList();
        return new AppModel(name, label, features, sources);
    }

    static EntityDef BuildEntity(string feature, string entity, YMap fields, IReadOnlyDictionary<string, string> folders)
    {
        var defs = new List<FieldDef>();
        foreach (var (key, node) in fields.Entries)
            defs.Add(BuildField(feature, entity, key.Value, (YMap)node, folders));
        return new EntityDef(feature, entity, defs);
    }

    static FieldDef BuildField(string feature, string entity, string name, YMap f, IReadOnlyDictionary<string, string> folders)
    {
        var fieldLabel = Label.ForField(feature, entity, name);
        if (f["ref"] is YScalar r)
        {
            var qualified = Qualify(feature, r.Value);
            var dot = qualified.IndexOf('.');
            var target = new ReferenceTarget(qualified, Naming.Table(folders[qualified[..dot]], qualified[(dot + 1)..]));
            return new FieldDef(name, FieldType.Ref, Naming.ReferenceColumn(name), fieldLabel,
                required: Bool(f["required"]), target: target);
        }
        var type = Rules.FieldRules.TypeOf(Text(f["type"]))
            ?? throw new InvalidOperationException($"Unvalidated field type '{Text(f["type"])}'");
        var values = (f["values"] as YSeq)?.Items.OfType<YScalar>().Select(v => v.Value).ToArray() ?? [];
        return new FieldDef(
            name, type, Naming.Column(name), fieldLabel,
            required: Bool(f["required"]), unique: Bool(f["unique"]),
            min: Number(f["min"]), max: Number(f["max"]),
            enumValues: values,
            enumLabels: values.Select(v => Label.ForEnumValue(feature, entity, name, v)).ToArray(),
            precision: (int?)Number(f["precision"]) ?? FieldDef.DefaultPrecision,
            scale: (int?)Number(f["scale"]) ?? FieldDef.DefaultScale);
    }

    /// <summary>Brand in feature catalogue → Catalogue.Brand; Customers.Customer stays as it is.</summary>
    static string Qualify(string feature, string reference) =>
        reference.Contains('.') ? reference : $"{Naming.PascalCase(feature)}.{reference}";

    static QueryDef BuildQuery(string feature, string name, YMap q, IReadOnlyDictionary<string, EntityDef> entities)
    {
        var from = Qualify(feature, Text(q["from"]));
        var root = entities[from];
        Rules.Terminal? Resolve(YScalar path) => Terminal(root, path.Value, entities);

        var select = ((YSeq)q["select"]!).Items.Select(Text).ToArray();
        var where = q["where"] is { } w
            ? Rules.QueryRules.ReadCondition(w, Resolve, $"query '{name}'", null)
                ?? throw new InvalidOperationException($"Unvalidated where in query '{name}'")
            : null;
        var orderBy = new List<OrderDef>();
        foreach (var item in (q["orderBy"] as YSeq)?.Items ?? [])
        {
            var path = Text(Rules.QueryRules.OrderPath(item));
            var descending = item is YMap m && m["dir"] is YScalar { Value: "desc" };
            orderBy.Add(new OrderDef(path, descending));
        }
        return new QueryDef(name, feature, from, select, where, orderBy);
    }

    /// <summary>Follows a validated path (brand.name) through reference targets to its last field.</summary>
    static Rules.Terminal Terminal(EntityDef entity, string path, IReadOnlyDictionary<string, EntityDef> entities)
    {
        var segs = path.Split('.');
        for (var i = 0; ; i++)
        {
            var field = entity.Field(segs[i]) ?? throw new InvalidOperationException($"Unvalidated path '{path}'");
            if (i == segs.Length - 1) return new Rules.Terminal(field.Type, field.EnumValues);
            entity = entities[field.Target?.QualifiedName ?? throw new InvalidOperationException($"Unvalidated path '{path}'")];
        }
    }

    static string Text(YNode? n) => ((YScalar)n!).Value;

    static string? OptionalText(YNode? n) => (n as YScalar)?.Value;

    static bool Bool(YNode? n) => n is YScalar s && YamlTreeLoader.ScalarToJson(s).Value is true;

    static decimal? Number(YNode? n) =>
        n is YScalar s ? decimal.Parse(s.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture) : null;
}
