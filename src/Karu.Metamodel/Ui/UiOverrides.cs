namespace Karu.Metamodel.Ui;

/// <summary>The UI overrides of every feature that has a <c>&lt;feature&gt;.ui.yaml</c> file (ADR-0007: overrides
/// only). Kept apart from <see cref="AppModel"/>: the application model never references the UI model.</summary>
/// <param name="Features">One entry per feature with a UI file, in manifest order.</param>
public sealed record UiOverrides(IReadOnlyList<FeatureUi> Features)
{
    /// <summary>No feature has a UI file.</summary>
    public static UiOverrides Empty { get; } = new([]);

    /// <summary>The overrides of a feature by folder name (e.g. catalogue). A feature without a UI file gets no
    /// pages and no declared navigation.</summary>
    public FeatureUi For(string featureFolder) =>
        Features.FirstOrDefault(f => f.Feature == featureFolder) ?? new FeatureUi(featureFolder, [], null);
}

/// <summary>The UI file of one feature.</summary>
/// <param name="Feature">Feature folder name, e.g. catalogue.</param>
/// <param name="Pages">Declared pages in file order.</param>
/// <param name="Navigation">Declared navigation groups, or null when the feature declares no navigation.</param>
public sealed record FeatureUi(string Feature, IReadOnlyList<PageDef> Pages, IReadOnlyList<NavGroupDef>? Navigation)
{
    /// <summary>The action hints of the <c>actions</c> block, in file order; empty when the file declares none.</summary>
    public IReadOnlyList<ActionHintDef> Actions { get; init; } = [];

    public PageDef? FindPage(string name) => Pages.FirstOrDefault(p => p.Name == name);

    /// <summary>The hint for a command of this feature by (unqualified) name, or null.</summary>
    public ActionHintDef? FindAction(string command) => Actions.FirstOrDefault(a => a.Command == command);
}

/// <summary>A presentation hint for a command's button (an <c>actions</c> entry of the UI file).</summary>
/// <param name="Command">Command name as written in the feature's application file, e.g. PublishProduct.</param>
/// <param name="Intent">primary, neutral or danger; null when the hint declares no intent.</param>
/// <param name="Confirm">Ask for confirmation before running; false when omitted.</param>
/// <param name="Hidden">Show no button; false when omitted.</param>
public sealed record ActionHintDef(string Command, string? Intent, bool Confirm, bool Hidden);

/// <summary>The template of a declared page.</summary>
public enum PageTemplate { List, Detail }

/// <summary>A declared page. A list page has a <see cref="Grid"/>, a detail page a <see cref="Form"/>.</summary>
/// <param name="Name">Page name, e.g. ProductList.</param>
/// <param name="Feature">Feature folder name, e.g. catalogue.</param>
public sealed record PageDef(string Name, string Feature, PageTemplate Template, GridDef? Grid, FormDef? Form)
{
    /// <summary>The named filter presets of a list page (<c>views</c>), in declaration order; empty when the page
    /// declares none (always empty for a detail page).</summary>
    public IReadOnlyList<ViewDef> Views { get; init; } = [];
    public IReadOnlyList<RelatedGridDef> Related { get; init; } = [];

    /// <summary>The view of this page by name (case-sensitive), or null when the page declares no such view.</summary>
    public ViewDef? FindView(string name) => Views.FirstOrDefault(v => v.Name == name);
}

/// <summary>A named filter preset of a list page (ADR-0024). Its condition uses only the page's user filters, so a
/// view only narrows what a user may already read.</summary>
/// <param name="Name">View name, e.g. DraftProducts; scoped to its page.</param>
/// <param name="Where">The view's condition on the grid query's entity, with the shorthand expanded and values typed by
/// the field.</param>
public sealed record ViewDef(string Name, ConditionDef Where);

/// <summary>The rows of a list page.</summary>
/// <param name="Query">Qualified query name, e.g. Catalogue.AllProducts.</param>
/// <param name="Columns">Select paths to show; the query's whole select when the file omits <c>columns</c>.</param>
/// <param name="UserFilters">Field paths of the query's entity that users may filter on; empty when omitted.</param>
public sealed record GridDef(string Query, IReadOnlyList<string> Columns, IReadOnlyList<string> UserFilters);

/// <summary>The fields of a detail page.</summary>
/// <param name="Entity">Qualified entity name, e.g. Catalogue.Product.</param>
/// <param name="Sections">Declared sections in file order; empty when omitted.</param>
public sealed record FormDef(string Entity, IReadOnlyList<SectionDef> Sections);

/// <summary>A titled group of form fields. <paramref name="Layout"/> is <see cref="SectionLayout.Grid"/> (two columns) or
/// <see cref="SectionLayout.Stacked"/> (one field per line, narrow).</summary>
public sealed record SectionDef(string Title, IReadOnlyList<string> Fields, string Layout = SectionLayout.Grid);

/// <summary>The values of a section's <c>layout</c> key.</summary>
public static class SectionLayout
{
    public const string Grid = "grid";
    public const string Stacked = "stacked";
}

/// <summary>A declared navigation group.</summary>
/// <param name="Label">Group label text.</param>
/// <param name="Items">The pages of the group, in declaration order.</param>
public sealed record NavGroupDef(string Label, IReadOnlyList<NavItemDef> Items)
{
    /// <summary>The optional icon name of the group, one of the fixed vocabulary of <c>ui.schema.json</c> (validated at
    /// load). Null when the group declares no icon: it is then omitted from metadata and the renderer falls back to the
    /// first letter of the label. Independent of label and items; never a CSS class or markup.</summary>
    public string? Icon { get; init; }
}

/// <summary>A navigation item resolved to a page: an entity item becomes <c>&lt;Entity&gt;List</c> of the entity's
/// feature.</summary>
/// <param name="Feature">Folder name of the page's feature, e.g. catalogue.</param>
/// <param name="Page">Page name, e.g. BrandList.</param>
public sealed record NavItemDef(string Feature, string Page)
{
    /// <summary>The view of the page the item opens with (<c>{ page, view }</c>), or null for the whole list.</summary>
    public string? View { get; init; }
}

/// <summary>A read-only query table correlated to the current detail record.</summary>
public sealed record RelatedGridDef(string Title, string Query, string Parameter, IReadOnlyList<string> Columns);
