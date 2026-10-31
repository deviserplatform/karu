using Karu.Metamodel;
using Karu.Metamodel.Ui;
using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model;

/// <summary>The outcome of building: either a metamodel (no errors) or only diagnostics. <see cref="Ui"/> holds the UI
/// overrides next to the application metamodel; it is <see cref="UiOverrides.Empty"/> when no feature has a UI file
/// or when building failed.</summary>
public sealed record BuildResult(AppModel? Model, IReadOnlyList<Diagnostic> Diagnostics)
{
    public UiOverrides Ui { get; init; } = UiOverrides.Empty;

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
        var model = BuildModel(loaded);
        return new BuildResult(model, diagnostics) { Ui = BuildUi(loaded, model) };
    }

    // ---- UI overrides (the UI rules have already checked every reference) ----

    static UiOverrides BuildUi(LoadedModel loaded, AppModel model)
    {
        // Declared page names per feature folder, so navigation items into other features resolve too.
        var declared = loaded.Features.ToDictionary(f => f.Folder,
            f => ((f.Ui?.Root as YMap)?["pages"] as YMap)?.Entries.Select(e => e.Key.Value).ToHashSet() ?? []);
        var features = new List<FeatureUi>();
        foreach (var f in loaded.Features)
            if (f.Ui?.Root is YMap root)
                features.Add(BuildFeatureUi(f.Folder, root, model, declared));
        return features.Count == 0 ? UiOverrides.Empty : new UiOverrides(features);
    }

    static FeatureUi BuildFeatureUi(string feature, YMap root, AppModel model, IReadOnlyDictionary<string, HashSet<string>> declared)
    {
        var pages = new List<PageDef>();
        foreach (var (key, node) in (root["pages"] as YMap)?.Entries ?? [])
        {
            var p = (YMap)node;
            var template = Text(p["template"]) == "detail" ? PageTemplate.Detail : PageTemplate.List;
            GridDef? grid = null;
            if (p["grid"] is YMap g)
            {
                var query = Qualify(feature, Text(g["query"]));
                var columns = g["columns"] is YSeq cs
                    ? cs.Items.Select(Text).ToArray()
                    : FindQuery(model, query)?.Select.ToArray() ?? [];
                grid = new GridDef(query, columns, (g["userFilters"] as YSeq)?.Items.Select(Text).ToArray() ?? []);
            }
            FormDef? form = null;
            if (p["form"] is YMap fm)
            {
                var sections = ((fm["sections"] as YSeq)?.Items ?? [])
                    .Select(s => (YMap)s)
                    .Select(s => new SectionDef(Text(s["title"]), ((YSeq)s["fields"]!).Items.Select(Text).ToArray()))
                    .ToArray();
                form = new FormDef(Qualify(feature, Text(fm["entity"])), sections);
            }
            pages.Add(new PageDef(key.Value, feature, template, grid, form));
        }

        List<NavGroupDef>? navigation = null;
        if (root["navigation"] is YSeq nav)
        {
            navigation = new List<NavGroupDef>();
            foreach (var group in nav.Items.Cast<YMap>())
            {
                var items = ((YSeq)group["items"]!).Items
                    .Select(i => i is YMap m ? NavItem(feature, Text(m["page"]), declared, model, entityItem: false)
                                             : NavItem(feature, Text(i), declared, model, entityItem: true))
                    .ToArray();
                navigation.Add(new NavGroupDef(Text(group["label"]), items));
            }
        }
        return new FeatureUi(feature, pages, navigation);
    }

    static QueryDef? FindQuery(AppModel model, string qualified) =>
        model.Queries.FirstOrDefault(q => q.QualifiedName == qualified);

    /// <summary>Resolves a navigation item (Name or Feature.Name) to a page: a declared page of the target feature, a
    /// computed page name, or (for a bare item, not <c>{ page }</c>) an entity, which means its <c>&lt;Entity&gt;List</c>.</summary>
    static NavItemDef NavItem(string feature, string item, IReadOnlyDictionary<string, HashSet<string>> declared, AppModel model, bool entityItem)
    {
        var target = feature;
        var name = item;
        var dot = item.IndexOf('.');
        if (dot >= 0)
        {
            var qualifier = item[..dot];
            name = item[(dot + 1)..];
            target = model.Features.FirstOrDefault(f => f.Qualifier == qualifier)?.Name ?? qualifier;
        }
        var isDeclaredPage = declared.TryGetValue(target, out var names) && names.Contains(name);
        if (!isDeclaredPage && entityItem && model.Features.FirstOrDefault(f => f.Name == target)?.Entities.Any(e => e.Name == name) == true)
            return new NavItemDef(target, name + "List");
        return new NavItemDef(target, name);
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
