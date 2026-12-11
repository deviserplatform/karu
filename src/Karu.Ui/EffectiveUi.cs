using System.Globalization;
using Karu.Metamodel;
using Karu.Metamodel.Ui;

namespace Karu.Ui;

/// <summary>
/// Computes the effective UI: the default pages and navigation of the application model merged with the features' UI
/// overrides (ADR-0007, design D4). The runtime metadata and <c>karu ui</c> both use it. Pure, no I/O. The overrides
/// are expected to have passed the UI rules (KARU401 to KARU405); a reference that does not resolve throws
/// <see cref="ArgumentException"/>.
/// <para>The UI is computed for a <see cref="Caller"/> (design D10): pages whose entity the caller may not read are
/// left out with their navigation items (and groups left empty), create pages and actions need create permission,
/// and list and detail pages carry the record actions the caller's roles allow. The overloads without a caller use
/// <see cref="Caller.Unrestricted"/>.</para>
/// </summary>
public static class EffectiveUi
{
    /// <summary>The effective UI of the whole model for <see cref="Caller.Unrestricted"/>.
    /// <see cref="UiMetadata.ModelCommit"/> is empty.</summary>
    public static UiMetadata Compute(AppModel model, UiOverrides ui) => Compute(model, ui, Caller.Unrestricted);

    /// <summary>The effective UI of the whole model for <paramref name="caller"/>. <see cref="UiMetadata.ModelCommit"/>
    /// is empty.</summary>
    public static UiMetadata Compute(AppModel model, UiOverrides ui, Caller caller)
    {
        var pages = Pages(model, ui, caller);
        var groups = model.Features.SelectMany(f => Navigation(ui, f, pages)).ToList();
        var notifications = NotificationsUi.Block(model);
        if (notifications is not null) pages.Add(new("", NotificationsUi.MyNotifications(), true)); // after the feature pages, before My approvals; no navigation item
        if (ApprovalsUi.Visible(model, caller))
        {
            var (page, group) = ApprovalsUi.MyApprovals(model, caller);
            pages.Add(new("", page, true));
            groups.Add(group);
        }
        return Envelope(model, pages.Where(p => p.Visible).ToList(), groups, notifications);
    }

    /// <summary>The effective UI restricted to one feature's pages and navigation groups, for
    /// <c>karu ui &lt;folder&gt; &lt;feature&gt;</c>, for <see cref="Caller.Unrestricted"/>.
    /// <paramref name="feature"/> is the folder name (e.g. catalogue); a feature that the model does not list throws
    /// <see cref="ArgumentException"/>.</summary>
    public static UiMetadata ComputeFeature(AppModel model, UiOverrides ui, string feature) =>
        ComputeFeature(model, ui, feature, Caller.Unrestricted);

    /// <summary>As <see cref="ComputeFeature(AppModel, UiOverrides, string)"/>, for <paramref name="caller"/>.</summary>
    public static UiMetadata ComputeFeature(AppModel model, UiOverrides ui, string feature, Caller caller)
    {
        var def = model.Features.FirstOrDefault(f => f.Name == feature)
            ?? throw new ArgumentException($"Feature '{feature}' is not listed in the model", nameof(feature));
        var pages = Pages(model, ui, caller);
        var groups = Navigation(ui, def, pages).ToList();
        return Envelope(model, pages.Where(p => p.Visible && p.Feature == feature).ToList(), groups);
    }

    /// <summary>A computed or declared page of a feature; <paramref name="Visible"/> is false when the caller may not
    /// see it (no read, or no create for a create page). Hidden pages still resolve navigation references.</summary>
    private sealed record Placed(string Feature, UiPage Page, bool Visible);

    private static UiMetadata Envelope(AppModel model, IReadOnlyList<Placed> pages, IReadOnlyList<UiNavGroup> groups, UiNotifications? notifications = null)
    {
        var first = groups.SelectMany(g => g.Items).FirstOrDefault();
        var route = first != null
            ? pages.FirstOrDefault(p => p.Page.Name == first.Page)?.Page.Route
            : null;
        var start = route != null && first!.View != null ? $"{route}?view={first.View}" : route;
        return new UiMetadata(
            new UiApp(model.Name, new UiLabel("app.label", model.Label)),
            ModelCommit: "",
            start ?? pages.FirstOrDefault()?.Page.Route ?? "",
            groups,
            pages.Select(p => p.Page).ToList(),
            notifications);
    }

    // ---- pages ----

    /// <summary>Per feature in manifest order: per entity List, Create, Detail (each replaced by the override of the
    /// same name), then the feature's added pages in UI-file order.</summary>
    private static List<Placed> Pages(AppModel model, UiOverrides ui, Caller caller)
    {
        var result = new List<Placed>();
        foreach (var feature in model.Features)
        {
            var fui = ui.For(feature.Name);
            var computedNames = new HashSet<string>();
            foreach (var entity in feature.Entities.Where(e => !e.IsChild))
            {
                foreach (var page in EntityPages(model, ui, fui, entity, caller))
                {
                    computedNames.Add(page.Name);
                    var def = fui.FindPage(page.Name);
                    var placed = def == null ? page : Declared(model, ui, def, page.Route, page.Title, caller);
                    result.Add(new(feature.Name, placed, Visible(model, placed, caller)));
                }
            }
            foreach (var def in fui.Pages.Where(p => !computedNames.Contains(p.Name)))
            {
                if (def.Form != null && model.FindEntity(def.Form.Entity)?.IsChild == true) continue;
                var route = $"{feature.Name}/{Naming.KebabCase(def.Name)}";
                var title = new UiLabel($"{feature.Name}.pages.{def.Name}", Naming.LabelText(def.Name));
                var placed = Declared(model, ui, def, route, title, caller);
                result.Add(new(feature.Name, placed, Visible(model, placed, caller)));
            }
        }
        return result;
    }

    /// <summary>A page is shown when the caller may read its entity; a form (create) page also needs create.</summary>
    private static bool Visible(AppModel model, UiPage page, Caller caller)
    {
        if (page.Template == "report")
            return model.SqlQueries.FirstOrDefault(q => q.QualifiedName == page.Query) is { } sql && Access.Allows(model, sql, caller);
        if (page.Entity is null) return true;
        var entity = EntityOf(model, page.Entity);
        return Access.Allows(model, entity, StandardAction.Read, caller)
            && (page.Template != "form" || Access.Allows(model, entity, StandardAction.Create, caller));
    }

    /// <summary>The entity of a page's <c>feature/Entity</c> reference.</summary>
    private static EntityDef EntityOf(AppModel model, string pageEntity)
    {
        var slash = pageEntity.IndexOf('/');
        var feature = pageEntity[..slash];
        var name = pageEntity[(slash + 1)..];
        return model.Features.FirstOrDefault(f => f.Name == feature)?.Entities.FirstOrDefault(e => e.Name == name)
            ?? throw new ArgumentException($"Page entity {pageEntity} is not in the model");
    }

    /// <summary>The computed List, Create and Detail pages of an entity. The create and detail pages share the
    /// sections of the entity's declared detail page, if any.</summary>
    private static UiPage[] EntityPages(AppModel model, UiOverrides ui, FeatureUi fui, EntityDef entity, Caller caller)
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
        var createSections = CreateSections(entity, sections);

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
            Actions = CreateActions(model, entity, caller),
            Columns = shown.Where(f => f.Type != FieldType.Value).Select(f => Map(model, f, column: true)).ToList(),
            DetailPage = detailName,
            RecordActions = RecordActions(model, ui, entity, caller),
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
            Fields = FormFields(model, entity, createSections),
            Sections = createSections,
            Children = Children(model, entity),
        };
        var detail = DetailPage(model, ui, entity, detailName, $"{route}/:id",
            new UiLabel($"{feature}.pages.{detailName}", entity.Label.Text), isDefault: true, fields, sections, caller);
        return entity.Allows(StandardAction.Create) ? [list, create, detail] : [list, detail];
    }

    /// <summary>A page declared in a UI file, with the route and title it gets (kept from the replaced page, or
    /// derived from its name).</summary>
    private static UiPage Declared(AppModel model, UiOverrides ui, PageDef def, string route, UiLabel title, Caller caller)
    {
        switch (def.Template)
        {
            case PageTemplate.List when def.Grid != null && model.SqlQueries.FirstOrDefault(q => q.QualifiedName == def.Grid.Query) is { } sql:
                return ReportPage(model, def, sql, route, title, caller);
            case PageTemplate.List when def.Grid != null:
                return QueryList(model, ui, def, def.Grid, route, title, caller);
            case PageTemplate.Detail when def.Form != null:
                var entity = model.FindEntity(def.Form.Entity)
                    ?? throw new ArgumentException($"Page {def.Name} names entity {def.Form.Entity}, which is not in the model");
                var sections = Sections(entity, def.Form, def.Name);
                return DetailPage(model, ui, entity, def.Name, route, title, isDefault: false, FormFields(model, entity, sections), sections, caller);
            default:
                throw new ArgumentException($"Page {def.Name} has template {def.Template} without its grid or form");
        }
    }

    /// <summary>A detail page: state fields, computed fields, the owner field and snapshots are marked read-only, and the page carries the caller's record actions
    /// and the first state machine's field as <see cref="UiPage.StateField"/>.</summary>
    private static UiPage DetailPage(AppModel model, UiOverrides ui, EntityDef entity, string name, string route, UiLabel title,
        bool isDefault, IReadOnlyList<UiField> fields, IReadOnlyList<UiSection> sections, Caller caller) => new()
    {
        Name = name,
        Template = "detail",
        Route = route,
        Title = title,
        IsDefault = isDefault,
        Entity = $"{entity.Feature}/{entity.Name}",
        DataEndpoint = $"/api/data/{entity.Feature}/{entity.Name}",
        Fields = fields.Select(f => PlatformSet(entity, f.Field) ? f with { ReadOnly = true } : f).ToList(),
        Sections = sections,
        ListPage = $"{entity.Name}List",
        RecordActions = RecordActions(model, ui, entity, caller),
        StateField = StateField(entity),
        Approvals = ApprovalsUi.ForEntity(model, entity, caller),
        Children = Children(model, entity),
        Related = Related(model, ui.For(entity.Feature).FindPage(name), caller),
    };

    private static IReadOnlyList<UiRelatedGrid>? Related(AppModel model, PageDef? page, Caller caller)
    {
        if (page is null || page.Related.Count == 0) return null;
        var grids = new List<UiRelatedGrid>();
        foreach (var (block, index) in page.Related.Select((block, index) => (block, index)))
        {
            var query = model.Queries.Single(q => q.QualifiedName == block.Query);
            var source = model.FindEntity(query.From)!;
            if (!Access.Allows(model, source, StandardAction.Read, caller)) continue;
            grids.Add(new UiRelatedGrid(new UiLabel($"{page.Feature}.pages.{page.Name}.related.{index + 1}", block.Title),
                $"/api/query/{query.Feature}/{query.Name}", block.Parameter, block.Columns.Select(path => PathColumn(model, source, path)).ToList()));
        }
        return grids.Count == 0 ? null : grids;
    }

    private static List<UiChildCollection>? Children(AppModel model, EntityDef entity)
    {
        if (entity.Children.Count == 0) return null;
        return entity.Children.Select(collection =>
        {
            var child = model.FindEntity(collection.Entity)
                ?? throw new ArgumentException($"Child collection {collection.Name} names entity {collection.Entity}, which is not in the model");
            // A composite child whose key holds its owner reference (add-composite-keys D5) leaves that part out: the parent supplies it.
            var fields = child.Fields.Where(f => !f.IsPlatform && f != child.OwnerField).Select(f => Map(model, f, column: false)).ToList();
            // Computed and snapshot fields are filled by the platform (add-reference-snapshot D8).
            fields = fields.Select(f => child.Field(f.Field) is { IsComputed: true } or { IsSnapshot: true } ? f with { ReadOnly = true } : f).ToList();
            return new UiChildCollection(collection.Name, ToUi(collection.Label), $"{child.Feature}/{child.Name}", fields);
        }).ToList();
    }

    /// <summary>The field of the entity's first state machine with its values and labels in declaration order.</summary>
    private static UiStateField? StateField(EntityDef entity)
    {
        if (entity.StateMachines.Count == 0) return null;
        var field = entity.Field(entity.StateMachines[0].Field)
            ?? throw new ArgumentException($"State machine of {entity.QualifiedName} names field {entity.StateMachines[0].Field}, which it does not declare");
        return new UiStateField(field.Name, Base(field).Values ?? []);
    }

    // ---- record actions ----

    private static readonly UiLabel UpdateLabel = new("karu.actions.update", "Edit");
    private static readonly UiLabel DeleteLabel = new("karu.actions.delete", "Delete");

    /// <summary>The record actions of <paramref name="entity"/> that the caller's roles allow, in <c>_actions</c> order
    /// (design D8): update, delete, then the entity's custom commands in declaration order. Hints come from the
    /// declaring feature's UI file; the hints of an explicit <c>kind</c> command apply to its standard action. A delete
    /// is danger and confirmed by default. Null when the caller may run none.</summary>
    private static List<UiRecordAction>? RecordActions(AppModel model, UiOverrides ui, EntityDef entity, Caller caller)
    {
        var result = new List<UiRecordAction>();
        if (entity.Allows(StandardAction.Update) && Access.Allows(model, entity, StandardAction.Update, caller))
            result.Add(Standard(ui, "update", UpdateLabel, Access.ExplicitCommand(model, entity, CommandKind.Update), null, false));
        if (entity.Allows(StandardAction.Delete) && Access.Allows(model, entity, StandardAction.Delete, caller))
            result.Add(Standard(ui, "delete", DeleteLabel, Access.ExplicitCommand(model, entity, CommandKind.Delete), "danger", true));
        foreach (var command in model.Commands.Where(c => c.Kind == CommandKind.Custom && c.Entity == entity.QualifiedName))
        {
            if (!Access.Allows(model, command, caller)) continue;
            var hint = ui.For(command.Feature).FindAction(command.Name);
            result.Add(new UiRecordAction
            {
                Name = command.Name,
                Label = ToUi(command.Label),
                Intent = hint?.Intent,
                Confirm = hint is { Confirm: true } ? true : null,
                Hidden = hint is { Hidden: true } ? true : null,
                Input = command.Input.Count == 0 ? null : command.Input.Select(f => Map(model, f, column: false)).ToList(),
            });
        }
        return result.Count == 0 ? null : result;
    }

    private static UiRecordAction Standard(UiOverrides ui, string name, UiLabel label, CommandDef? explicitCommand,
        string? defaultIntent, bool defaultConfirm)
    {
        var hint = explicitCommand == null ? null : ui.For(explicitCommand.Feature).FindAction(explicitCommand.Name);
        return new UiRecordAction
        {
            Name = name,
            Label = label,
            Intent = hint?.Intent ?? defaultIntent,
            Confirm = defaultConfirm || hint is { Confirm: true } ? true : null,
            Hidden = hint is { Hidden: true } ? true : null,
        };
    }

    /// <summary>A list page on a named query: rows from /api/list, path columns, the source entity's create action and
    /// detail page, and the user filters.</summary>
    private static UiPage QueryList(AppModel model, UiOverrides ui, PageDef def, GridDef grid, string route, UiLabel title, Caller caller)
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
            Actions = CreateActions(model, source, caller),
            Columns = grid.Columns.Select(path => PathColumn(model, source, path)).ToList(),
            Query = query.QualifiedName,
            DetailPage = $"{source.Name}Detail",
            Filters = Filters(model, source, grid.UserFilters),
            Views = def.Views.Count == 0 ? null : def.Views.Select(v => View(def, v)).ToList(),
            RecordActions = RecordActions(model, ui, source, caller),
            Params = ParamFields(model, query.Params, caller),
        };
    }

    /// <summary>A report: a list page on a sql query (design D12). Rows come from /api/list; there is no entity, create
    /// action, detail page, user filter, view or record action, and the columns are not sortable.</summary>
    private static UiPage ReportPage(AppModel model, PageDef def, SqlQueryDef query, string route, UiLabel title, Caller caller)
    {
        var columns = def.Grid!.Columns.Select(name =>
            (query.Columns.FirstOrDefault(c => c.Name == name)
                ?? throw new ArgumentException($"Page {def.Name} shows column {name}, which sql query {query.QualifiedName} does not declare")).Field)
            .Select(f => Base(f)).ToList();
        return new UiPage
        {
            Name = def.Name,
            Template = "report",
            Route = route,
            Title = title,
            IsDefault = false,
            DataEndpoint = $"/api/list/{def.Feature}/{def.Name}",
            Columns = columns,
            Query = query.QualifiedName,
            Params = ParamFields(model, query.Params, caller),
            MaxRows = query.MaxRows,
        };
    }

    /// <summary>The parameters of a query as fields, in declaration order: the type (<c>ref</c> for a reference),
    /// <c>required: true</c> only when required, and for a reference the target's lookup endpoint when the caller may read
    /// the target and always the target's label (<c>targetLabel</c>). Null when the query has no parameters.</summary>
    private static List<UiField>? ParamFields(AppModel model, IReadOnlyList<QueryParamDef> defs, Caller caller)
    {
        if (defs.Count == 0) return null;
        return defs.Select(p =>
        {
            var target = p.Field.Type == FieldType.Ref && p.Field.Target is { } t ? model.FindEntity(t.QualifiedName) : null;
            return Base(p.Field) with
            {
                Scale = null,
                Required = p.Required ? true : null,
                Lookup = target != null && Access.Allows(model, target, StandardAction.Read, caller)
                    ? $"/api/lookup/{target.Feature}/{target.Name}" : null,
                TargetLabel = target != null ? ToUi(target.Label) : null,
            };
        }).ToList();
    }

    /// <summary>The user filters of a grid, without fields that are not stored (design D10: KARU907 refuses them in YAML,
    /// and a code-built model never offers them); null when none is left.</summary>
    private static List<UiField>? Filters(AppModel model, EntityDef source, IReadOnlyList<string> paths)
    {
        var filters = paths.Where(path => Resolve(model, source, path)[^1].HasColumn)
            .Select(path => PathFilter(model, source, path)).ToList();
        return filters.Count == 0 ? null : filters;
    }

    /// <summary>A view of a list page (design D8): label key <c>&lt;feature&gt;.pages.&lt;Page&gt;.views.&lt;View&gt;</c>, text
    /// the name split into words, and the condition in explicit form.</summary>
    private static UiView View(PageDef page, ViewDef view) =>
        new(view.Name, ViewLabel(page.Feature, page.Name, view.Name), ViewWhere.From(view.Where));

    private static UiLabel ViewLabel(string feature, string page, string view) =>
        new($"{feature}.pages.{page}.views.{view}", Naming.LabelText(view));

    /// <summary>The create action of a list page, or null when the caller may not create.</summary>
    private static List<UiAction>? CreateActions(AppModel model, EntityDef entity, Caller caller) =>
        entity.Allows(StandardAction.Create) && Access.Allows(model, entity, StandardAction.Create, caller) ? [CreateAction(entity)] : null;

    private static UiAction CreateAction(EntityDef entity) =>
        new("create", new UiLabel($"{entity.Feature}.actions.create", CreateText(entity)), $"{entity.Name}Create");

    private static string CreateText(EntityDef entity) => $"New {LowerFirst(entity.Label.Text)}";

    // ---- sections ----

    /// <summary>The declared sections (title key <c>&lt;feature&gt;.pages.&lt;Page&gt;.sections.&lt;n&gt;</c>), then one
    /// untitled section with the remaining declared fields in declaration order, left out when empty.</summary>
    private static List<UiSection> Sections(EntityDef entity, FormDef? form, string pageName)
    {
        var shown = entity.Fields.Where(f => !f.IsPlatform).Select(f => f.Name).ToList();
        // An assigned key is typed in by the user, so it is the first form field (add-record-keys D14); every part of a
        // composite key is one, first and in key order (add-composite-keys D7).
        var assigned = AssignedKeyFields(entity);
        if (assigned.Count > 0)
        {
            shown.RemoveAll(assigned.Contains);
            shown.InsertRange(0, assigned);
        }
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
            result.Add(new UiSection(new UiLabel($"{entity.Feature}.pages.{pageName}.sections.{i + 1}", section.Title), section.Fields, section.Layout));
        }
        var unplaced = assigned.Where(n => !used.Contains(n)).ToList();
        if (unplaced.Count > 0 && result.Count > 0)
        {
            result[0] = result[0] with { Fields = [.. unplaced, .. result[0].Fields] };
            used.UnionWith(unplaced);
        }
        var rest = shown.Where(n => !used.Contains(n)).ToList();
        if (rest.Count > 0) result.Add(new UiSection(null, rest));
        return result;
    }

    /// <summary>True for a field the user never edits: a state field, a computed field, the owner field of an
    /// ownership (add-record-ownership D6), or a snapshot (add-reference-snapshot D8).</summary>
    private static bool PlatformSet(EntityDef entity, string name) =>
        entity.StateMachine(name) != null || entity.Field(name) is { IsComputed: true } or { IsSnapshot: true }
        || (entity.Field(name) is { } f && entity.IsOwnerField(f));

    /// <summary>The create page's sections: the detail sections without state fields, computed fields, the owner field
    /// and snapshots, dropping sections left empty.</summary>
    private static List<UiSection> CreateSections(EntityDef entity, IReadOnlyList<UiSection> sections) =>
        sections.Select(s => s with
            {
                Fields = s.Fields.Where(n => !PlatformSet(entity, n)).ToList(),
            })
            .Where(s => s.Fields.Count > 0)
            .ToList();

    /// <summary>The form fields of an entity in section order.</summary>
    private static List<UiField> FormFields(AppModel model, EntityDef entity, IReadOnlyList<UiSection> sections)
    {
        var composite = entity.Key.Parts.Count > 1 ? AssignedKeyFields(entity) : [];
        return sections.SelectMany(s => s.Fields)
            .Select(n =>
            {
                var field = Map(model, entity.Field(n)!, column: false);
                return composite.Contains(n) ? field with { Key = true } : field;
            })
            .ToList();
    }

    /// <summary>The names of the key fields the user types in, in key order: the id of an assigned single key, every part
    /// of a composite key; none for a generated key or a child entity.</summary>
    private static List<string> AssignedKeyFields(EntityDef entity) =>
        !entity.Key.Assigned || entity.Owner is not null ? []
        : entity.Key.Parts.Count > 1 ? [.. entity.Key.Parts.Select(p => p.Name)]
        : [entity.Id.Name];

    // ---- navigation ----

    /// <summary>The declared groups of a feature (label key <c>&lt;feature&gt;.navigation.&lt;n&gt;</c>), or its default
    /// group with the list page of each entity. Items carry the title of the page they point to, or the view's label
    /// for an item that names a view. Items whose page the
    /// caller may not see are left out, and so are groups left empty (the label number keeps the declared
    /// position).</summary>
    private static IEnumerable<UiNavGroup> Navigation(UiOverrides ui, FeatureDef feature, IReadOnlyList<Placed> pages)
    {
        Placed Find(string featureFolder, string name) =>
            pages.FirstOrDefault(p => p.Feature == featureFolder && p.Page.Name == name)
            ?? throw new ArgumentException($"Navigation of {feature.Name} points to page {featureFolder}.{name}, which does not exist");

        List<UiNavItem> Items(IEnumerable<(Placed Placed, string? View)> placed) =>
            placed.ToList().Where(p => p.Placed.Visible).Select(p => Item(p.Placed, p.View)).ToList();

        // An item with a view opens the page with that view and carries the view's label.
        UiNavItem Item(Placed placed, string? view)
        {
            if (view == null) return new UiNavItem(placed.Page.Title, placed.Page.Name);
            var shown = placed.Page.Views?.FirstOrDefault(v => v.Name == view)
                ?? throw new ArgumentException($"Navigation of {feature.Name} points to view {view} of page {placed.Feature}.{placed.Page.Name}, which it does not declare");
            return new UiNavItem(shown.Label, placed.Page.Name) { View = view };
        }

        if (ui.For(feature.Name).Navigation is { } declared)
        {
            foreach (var (group, i) in declared.Select((g, i) => (g, i)))
            {
                var items = Items(group.Items.Select(it => (Find(it.Feature, it.Page), it.View)));
                if (items.Count > 0)
                    yield return new UiNavGroup(new UiLabel($"{feature.Name}.navigation.{i + 1}", group.Label), items) { Icon = group.Icon };
            }
            yield break;
        }
        var defaults = Items(feature.Entities.Where(e => !e.IsChild).Select(e => (Find(feature.Name, $"{e.Name}List"), (string?)null)));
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
            {
                if (field.Type == FieldType.Value && i == segments.Length - 2)
                {
                    field = field.Part(segments[i + 1])
                        ?? throw new ArgumentException($"Path {path} does not resolve from {source.QualifiedName}");
                    result.Add(field);
                    break;
                }
                entity = field.Target is { } t ? model.FindEntity(t.QualifiedName) : null;
            }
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
        return Base(last, model) with
        {
            Field = path,
            Label = PathLabel(source, path, fields),
            Lookup = last.Type == FieldType.Ref ? LookupEndpoint(model, last) : null,
            Ops = FilterOps.For(last),
        };
    }

    private static UiField Base(FieldDef f, AppModel? model = null)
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
            // Value fields carry their parts as form fields (add-children-and-value-objects group 9).
            FieldType.Value => "value",
            // Only the assigned key is ever a form field (add-record-keys D14): text, or a whole number.
            FieldType.Id => f.KeyType == KeyType.Int ? "int" : "string",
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
            Fields = f.Type == FieldType.Value
                ? f.Parts.Select(p => Map(model!, p, column: false)).ToList()
                : null,
        };
    }

    private static UiField Map(AppModel model, FieldDef f, bool column)
    {
        var field = Base(f, model);
        // A column is sortable unless it has no database column (a computed field that is not stored, design D10).
        if (column) return field with { Sortable = f.HasColumn ? true : null };

        var mapped = MapForm(model, f, field);
        // requiredWhen replaces the static required flag (design D12); readonlyWhen adds nothing.
        return f.RequiredWhen is { } cond
            ? mapped with { Required = null, RequiredWhen = ViewWhere.From(cond) }
            : mapped;
    }

    private static UiField MapForm(AppModel model, FieldDef f, UiField field)
    {
        return f.Type switch
        {
            // The assigned key (add-record-keys D14): required; a string key has its length, an integer key starts at 1.
            FieldType.Id => f.KeyType == KeyType.Int
                ? field with { Required = true, Min = 1L, Key = true }
                : field with { Required = true, MaxLength = f.Max is { } max ? (int)max : null, Key = true },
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
