using System.Globalization;
using Karu.Metamodel;
using Karu.Metamodel.Ui;

namespace Karu.Ui;

/// <summary>
/// Computes the effective UI: the default pages and navigation of the application model merged with the features' UI
/// overrides (ADR-0007, design D4). The runtime metadata and <c>karu ui</c> both use it. Pure, no I/O. The overrides
/// are expected to have passed the UI rules (KARU401 to KARU405); a reference that does not resolve throws
/// <see cref="ArgumentException"/>.
/// </summary>
public static class EffectiveUi
{
    /// <summary>The effective UI of the whole model. <see cref="UiMetadata.ModelCommit"/> is empty.</summary>
    public static UiMetadata Compute(AppModel model, UiOverrides ui)
    {
        var pages = Pages(model, ui);
        var groups = model.Features.SelectMany(f => Navigation(model, ui, f, pages)).ToList();
        return Envelope(model, pages, groups);
    }

    /// <summary>The effective UI restricted to one feature's pages and navigation groups, for
    /// <c>karu ui &lt;folder&gt; &lt;feature&gt;</c>. <paramref name="feature"/> is the folder name (e.g. catalogue);
    /// a feature that the model does not list throws <see cref="ArgumentException"/>.</summary>
    public static UiMetadata ComputeFeature(AppModel model, UiOverrides ui, string feature)
    {
        var def = model.Features.FirstOrDefault(f => f.Name == feature)
            ?? throw new ArgumentException($"Feature '{feature}' is not listed in the model", nameof(feature));
        var pages = Pages(model, ui);
        var groups = Navigation(model, ui, def, pages).ToList();
        return Envelope(model, pages.Where(p => p.Feature == feature).ToList(), groups);
    }

    private sealed record Placed(string Feature, UiPage Page);

    private static UiMetadata Envelope(AppModel model, IReadOnlyList<Placed> pages, IReadOnlyList<UiNavGroup> groups)
    {
        var first = groups.SelectMany(g => g.Items).FirstOrDefault();
        var start = first != null
            ? pages.FirstOrDefault(p => p.Page.Name == first.Page)?.Page.Route
            : null;
        return new UiMetadata(
            new UiApp(model.Name, new UiLabel("app.label", model.Label)),
            ModelCommit: "",
            start ?? pages.FirstOrDefault()?.Page.Route ?? "",
            groups,
            pages.Select(p => p.Page).ToList());
    }

    // ---- pages ----

    /// <summary>Per feature in manifest order: per entity List, Create, Detail (each replaced by the override of the
    /// same name), then the feature's added pages in UI-file order.</summary>
    private static List<Placed> Pages(AppModel model, UiOverrides ui)
    {
        var result = new List<Placed>();
        foreach (var feature in model.Features)
        {
            var fui = ui.For(feature.Name);
            var computedNames = new HashSet<string>();
            foreach (var entity in feature.Entities)
            {
                foreach (var page in EntityPages(model, fui, entity))
                {
                    computedNames.Add(page.Name);
                    var def = fui.FindPage(page.Name);
                    result.Add(new(feature.Name, def == null ? page : Declared(model, fui, def, page.Route, page.Title)));
                }
            }
            foreach (var def in fui.Pages.Where(p => !computedNames.Contains(p.Name)))
            {
                var route = $"{feature.Name}/{Naming.KebabCase(def.Name)}";
                var title = new UiLabel($"{feature.Name}.pages.{def.Name}", Naming.LabelText(def.Name));
                result.Add(new(feature.Name, Declared(model, fui, def, route, title)));
            }
        }
        return result;
    }

    /// <summary>The computed List, Create and Detail pages of an entity. The create and detail pages share the
    /// sections of the entity's declared detail page, if any.</summary>
    private static UiPage[] EntityPages(AppModel model, FeatureUi fui, EntityDef entity)
    {
        var feature = entity.Feature;
        var route = $"{feature}/{Naming.KebabCase(entity.Name)}";
        var listName = $"{entity.Name}List";
        var createName = $"{entity.Name}Create";
        var detailName = $"{entity.Name}Detail";
        var qualified = $"{feature}/{entity.Name}";
        var endpoint = $"/api/data/{qualified}";
        var shown = entity.Fields.Where(f => !f.IsPlatform).ToList();

        var declaredDetail = fui.Pages.FirstOrDefault(p =>
            p is { Template: PageTemplate.Detail, Form: not null } && p.Form.Entity == entity.QualifiedName && p.Name == detailName)
            ?? fui.Pages.FirstOrDefault(p => p is { Template: PageTemplate.Detail, Form: not null } && p.Form.Entity == entity.QualifiedName);
        var sections = declaredDetail != null
            ? Sections(entity, declaredDetail.Form!, declaredDetail.Name)
            : Sections(entity, null, detailName);
        var fields = FormFields(model, entity, sections);

        var list = new UiPage
        {
            Name = listName,
            Template = "list",
            Route = route,
            Title = new UiLabel($"{feature}.pages.{listName}", Naming.Plural(entity.Label.Text)),
            IsDefault = true,
            Entity = qualified,
            DataEndpoint = endpoint,
            DefaultSort = new UiSort("id", "asc"),
            Actions = [CreateAction(entity)],
            Columns = shown.Select(f => Map(model, f, column: true)).ToList(),
            DetailPage = detailName,
        };
        var create = new UiPage
        {
            Name = createName,
            Template = "form",
            Route = $"{route}/new",
            Title = new UiLabel($"{feature}.pages.{createName}", CreateText(entity)),
            IsDefault = true,
            Entity = qualified,
            DataEndpoint = endpoint,
            Fields = fields,
            Sections = sections,
        };
        var detail = DetailPage(entity, detailName, $"{route}/:id",
            new UiLabel($"{feature}.pages.{detailName}", entity.Label.Text), isDefault: true, fields, sections);
        return [list, create, detail];
    }

    /// <summary>A page declared in a UI file, with the route and title it gets (kept from the replaced page, or
    /// derived from its name).</summary>
    private static UiPage Declared(AppModel model, FeatureUi fui, PageDef def, string route, UiLabel title)
    {
        switch (def.Template)
        {
            case PageTemplate.List when def.Grid != null:
                return QueryList(model, def, def.Grid, route, title);
            case PageTemplate.Detail when def.Form != null:
                var entity = model.FindEntity(def.Form.Entity)
                    ?? throw new ArgumentException($"Page {def.Name} names entity {def.Form.Entity}, which is not in the model");
                var sections = Sections(entity, def.Form, def.Name);
                return DetailPage(entity, def.Name, route, title, isDefault: false, FormFields(model, entity, sections), sections);
            default:
                throw new ArgumentException($"Page {def.Name} has template {def.Template} without its grid or form");
        }
    }

    private static UiPage DetailPage(EntityDef entity, string name, string route, UiLabel title, bool isDefault,
        IReadOnlyList<UiField> fields, IReadOnlyList<UiSection> sections) => new()
    {
        Name = name,
        Template = "detail",
        Route = route,
        Title = title,
        IsDefault = isDefault,
        Entity = $"{entity.Feature}/{entity.Name}",
        DataEndpoint = $"/api/data/{entity.Feature}/{entity.Name}",
        Fields = fields,
        Sections = sections,
        ListPage = $"{entity.Name}List",
    };

    /// <summary>A list page on a named query: rows from /api/list, path columns, the source entity's create action and
    /// detail page, and the user filters.</summary>
    private static UiPage QueryList(AppModel model, PageDef def, GridDef grid, string route, UiLabel title)
    {
        var query = model.Queries.FirstOrDefault(q => q.QualifiedName == grid.Query)
            ?? throw new ArgumentException($"Page {def.Name} names query {grid.Query}, which is not in the model");
        var source = model.FindEntity(query.From)
            ?? throw new ArgumentException($"Query {query.QualifiedName} reads {query.From}, which is not in the model");
        return new UiPage
        {
            Name = def.Name,
            Template = "list",
            Route = route,
            Title = title,
            IsDefault = false,
            Entity = $"{source.Feature}/{source.Name}",
            DataEndpoint = $"/api/list/{def.Feature}/{def.Name}",
            Actions = [CreateAction(source)],
            Columns = grid.Columns.Select(path => PathColumn(model, source, path)).ToList(),
            Query = query.QualifiedName,
            DetailPage = $"{source.Name}Detail",
            Filters = grid.UserFilters.Count == 0 ? null : grid.UserFilters.Select(path => PathFilter(model, source, path)).ToList(),
        };
    }

    private static UiAction CreateAction(EntityDef entity) =>
        new("create", new UiLabel($"{entity.Feature}.actions.create", CreateText(entity)), $"{entity.Name}Create");

    private static string CreateText(EntityDef entity) => $"New {LowerFirst(entity.Label.Text)}";

    // ---- sections ----

    /// <summary>The declared sections (title key <c>&lt;feature&gt;.pages.&lt;Page&gt;.sections.&lt;n&gt;</c>), then one
    /// untitled section with the remaining declared fields in declaration order, left out when empty.</summary>
    private static List<UiSection> Sections(EntityDef entity, FormDef? form, string pageName)
    {
        var shown = entity.Fields.Where(f => !f.IsPlatform).Select(f => f.Name).ToList();
        var result = new List<UiSection>();
        var used = new HashSet<string>();
        foreach (var (section, i) in (form?.Sections ?? []).Select((s, i) => (s, i)))
        {
            foreach (var name in section.Fields)
            {
                if (!shown.Contains(name))
                    throw new ArgumentException($"Page {pageName} section '{section.Title}' names field {name}, which {entity.Name} does not show");
                used.Add(name);
            }
            result.Add(new UiSection(new UiLabel($"{entity.Feature}.pages.{pageName}.sections.{i + 1}", section.Title), section.Fields));
        }
        var rest = shown.Where(n => !used.Contains(n)).ToList();
        if (rest.Count > 0) result.Add(new UiSection(null, rest));
        return result;
    }

    /// <summary>The form fields of an entity in section order.</summary>
    private static List<UiField> FormFields(AppModel model, EntityDef entity, IReadOnlyList<UiSection> sections) =>
        sections.SelectMany(s => s.Fields).Select(n => Map(model, entity.Field(n)!, column: false)).ToList();

    // ---- navigation ----

    /// <summary>The declared groups of a feature (label key <c>&lt;feature&gt;.navigation.&lt;n&gt;</c>), or its default
    /// group with the list page of each entity. Items carry the title of the page they point to.</summary>
    private static IEnumerable<UiNavGroup> Navigation(AppModel model, UiOverrides ui, FeatureDef feature, IReadOnlyList<Placed> pages)
    {
        UiPage Find(string featureFolder, string name) =>
            pages.FirstOrDefault(p => p.Feature == featureFolder && p.Page.Name == name)?.Page
            ?? throw new ArgumentException($"Navigation of {feature.Name} points to page {featureFolder}.{name}, which does not exist");

        if (ui.For(feature.Name).Navigation is { } declared)
        {
            foreach (var (group, i) in declared.Select((g, i) => (g, i)))
            {
                var items = group.Items.Select(it => Find(it.Feature, it.Page)).Select(p => new UiNavItem(p.Title, p.Name)).ToList();
                yield return new UiNavGroup(new UiLabel($"{feature.Name}.navigation.{i + 1}", group.Label), items);
            }
            yield break;
        }
        var defaults = feature.Entities.Select(e => Find(feature.Name, $"{e.Name}List")).Select(p => new UiNavItem(p.Title, p.Name)).ToList();
        if (defaults.Count > 0)
            yield return new UiNavGroup(new UiLabel($"{feature.Name}.label", feature.Qualifier), defaults);
    }

    // ---- fields and paths ----

    /// <summary>Resolves a field path (e.g. brand.name) from <paramref name="source"/>: every segment but the last is a
    /// reference field.</summary>
    private static List<FieldDef> Resolve(AppModel model, EntityDef source, string path)
    {
        var segments = path.Split('.');
        var result = new List<FieldDef>();
        var entity = source;
        for (var i = 0; i < segments.Length; i++)
        {
            var field = entity?.Field(segments[i])
                ?? throw new ArgumentException($"Path {path} does not resolve from {source.QualifiedName}");
            result.Add(field);
            if (i < segments.Length - 1)
                entity = field.Target is { } t ? model.FindEntity(t.QualifiedName) : null;
        }
        return result;
    }

    /// <summary>One segment: the field's label. Longer: key <c>&lt;feature&gt;.&lt;Entity&gt;.&lt;path&gt;</c> of the
    /// source entity, text the segments' labels joined by spaces, every word after the first in lower case.</summary>
    private static UiLabel PathLabel(EntityDef source, string path, IReadOnlyList<FieldDef> fields)
    {
        if (fields.Count == 1) return ToUi(fields[0].Label);
        var words = string.Join(' ', fields.Select(f => f.Label.Text)).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var text = string.Join(' ', words.Select((w, i) => i == 0 ? w : w.ToLowerInvariant()));
        return new UiLabel($"{source.Feature}.{source.Name}.{path}", text);
    }

    private static UiField PathColumn(AppModel model, EntityDef source, string path)
    {
        var fields = Resolve(model, source, path);
        return Map(model, fields[^1], column: true) with { Field = path, Label = PathLabel(source, path, fields) };
    }

    private static UiField PathFilter(AppModel model, EntityDef source, string path)
    {
        var fields = Resolve(model, source, path);
        var last = fields[^1];
        return Base(last) with
        {
            Field = path,
            Label = PathLabel(source, path, fields),
            Lookup = last.Type == FieldType.Ref ? LookupEndpoint(model, last) : null,
            Ops = FilterOps.For(last),
        };
    }

    private static UiField Base(FieldDef f)
    {
        var type = f.Type switch
        {
            FieldType.String => "string",
            FieldType.Int => "int",
            FieldType.Decimal => "decimal",
            FieldType.Bool => "bool",
            FieldType.Date => "date",
            FieldType.DateTime => "datetime",
            FieldType.Enum => "enum",
            FieldType.Ref => "ref",
            _ => throw new ArgumentException($"Field {f.Name} has type {f.Type}, which has no UI type"),
        };
        var values = f.Type == FieldType.Enum
            ? f.EnumValues.Select((v, i) => new UiEnumValue(v, i < f.EnumLabels.Count ? ToUi(f.EnumLabels[i]) : new UiLabel(v, v))).ToList()
            : null;
        return new UiField
        {
            Field = f.Name,
            Label = ToUi(f.Label),
            Type = type,
            Scale = f.Type == FieldType.Decimal ? f.Scale : null,
            Values = values,
        };
    }

    private static UiField Map(AppModel model, FieldDef f, bool column)
    {
        var field = Base(f);
        if (column) return field with { Sortable = true };

        return f.Type switch
        {
            FieldType.String => field with
            {
                Required = f.Required ? true : null,
                MinLength = f.Min is { } mn ? (int)mn : null,
                MaxLength = f.Max is { } mx ? (int)mx : null,
            },
            FieldType.Int => field with
            {
                Required = f.Required ? true : null,
                Min = f.Min is { } mn ? (long)mn : null,
                Max = f.Max is { } mx ? (long)mx : null,
            },
            FieldType.Decimal => field with
            {
                Required = f.Required ? true : null,
                Min = f.Min is { } mn ? Plain(mn) : null,
                Max = f.Max is { } mx ? Plain(mx) : null,
            },
            FieldType.Ref => field with
            {
                Required = f.Required ? true : null,
                Lookup = LookupEndpoint(model, f),
            },
            _ => field with { Required = f.Required ? true : null },
        };
    }

    /// <summary>The target entity's lookup endpoint, /api/lookup/{feature folder}/{Entity}. The folder comes from the
    /// model, not from lowercasing the qualifier (order-management has qualifier OrderManagement).</summary>
    private static string LookupEndpoint(AppModel model, FieldDef f)
    {
        var target = model.FindEntity(f.Target!.QualifiedName)
            ?? throw new ArgumentException($"Reference field {f.Name} targets {f.Target.QualifiedName}, which is not in the model");
        return $"/api/lookup/{target.Feature}/{target.Name}";
    }

    private static UiLabel ToUi(Label l) => new(l.Key, l.Text);

    private static string LowerFirst(string s) => s.Length == 0 ? s : char.ToLowerInvariant(s[0]) + s[1..];

    /// <summary>Invariant decimal text without trailing zeros: 0.00 → "0", 1.50 → "1.5".</summary>
    private static string Plain(decimal d) => (d / 1.0000000000000000000000000000m).ToString(CultureInfo.InvariantCulture);
}
