using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Karu.Metamodel.Ui;

namespace Karu.Ui;

/// <summary>Translatable text as served to the renderer.</summary>
public sealed record UiLabel(string Key, string Text);

public sealed record UiApp(string Name, UiLabel Label);

public sealed record UiEnumValue(string Value, UiLabel Label);

/// <summary>
/// A column or a form field. Min/max are a string for decimals, a number for ints, absent for strings
/// (which use MinLength/MaxLength). Lookup is the target's lookup endpoint, set on reference form fields only.
/// </summary>
public sealed record UiField
{
    public required string Field { get; init; }
    public required UiLabel Label { get; init; }
    public required string Type { get; init; }
    public bool? Required { get; init; }
    /// <summary>Create, form and detail fields with a field <c>requiredWhen</c>: the condition in its explicit form
    /// (<c>ViewWhere.From</c>); such a field has no <see cref="Required"/>. Absent otherwise.</summary>
    public JsonObject? RequiredWhen { get; init; }
    public object? Min { get; init; }
    public object? Max { get; init; }
    public int? MinLength { get; init; }
    public int? MaxLength { get; init; }
    public int? Scale { get; init; }
    public IReadOnlyList<UiEnumValue>? Values { get; init; }
    public string? Lookup { get; init; }
    /// <summary>Reference query parameters only: the label of the target entity (what the parameter's invalid-value message
    /// names), set even when <see cref="Lookup"/> is absent because the caller may not read the target.</summary>
    public UiLabel? TargetLabel { get; init; }
    public bool? Sortable { get; init; }
    /// <summary>User filters only: the operators offered for this field (<c>FilterOps.For</c>).</summary>
    public IReadOnlyList<string>? Ops { get; init; }
    /// <summary>Detail pages: true on a field the user cannot edit (state fields and computed fields); absent otherwise.</summary>
    public bool? ReadOnly { get; init; }
    /// <summary>Value-object form fields: the scalar part fields in declaration order.</summary>
    public IReadOnlyList<UiField>? Fields { get; init; }
    /// <summary>True on the form field of an assigned record key (add-record-keys D14): an input when the record is
    /// created, read-only once it exists. Absent otherwise.</summary>
    public bool? Key { get; init; }
}

/// <summary>A child collection rendered as a nested form grid.</summary>
public sealed record UiChildCollection(string Name, UiLabel Label, string Entity, IReadOnlyList<UiField> Fields);

public sealed record UiAction(string Name, UiLabel Label, string Page);

public sealed record UiSort(string Field, string Dir);

public sealed record UiPage
{
    public required string Name { get; init; }
    public required string Template { get; init; }
    public required string Route { get; init; }
    public required UiLabel Title { get; init; }
    public bool IsDefault { get; init; }
    public string? Entity { get; init; }
    public required string DataEndpoint { get; init; }
    public UiApprovals? Approvals { get; init; }
    public IReadOnlyList<UiRelatedGrid>? Related { get; init; }
    public IReadOnlyList<UiField>? Columns { get; init; }
    public IReadOnlyList<UiAction>? Actions { get; init; }
    public UiSort? DefaultSort { get; init; }
    public IReadOnlyList<UiField>? Fields { get; init; }
    /// <summary>Query list pages: the qualified query name, e.g. Catalogue.AllProducts.</summary>
    public string? Query { get; init; }
    /// <summary>List pages: the name of the detail page a row opens, e.g. ProductDetail.</summary>
    public string? DetailPage { get; init; }
    /// <summary>List pages: one user filter per <c>userFilters</c> item, with <see cref="UiField.Ops"/>; null when the
    /// page offers none.</summary>
    public IReadOnlyList<UiField>? Filters { get; init; }
    /// <summary>Query list pages that declare views: the views in declaration order (design D8); null otherwise.</summary>
    public IReadOnlyList<UiView>? Views { get; init; }
    /// <summary>Form and detail pages: <see cref="Fields"/> grouped in order; the last section may be untitled.</summary>
    public IReadOnlyList<UiSection>? Sections { get; init; }
    /// <summary>Detail pages: the name of the entity's list page, e.g. ProductList.</summary>
    public string? ListPage { get; init; }
    /// <summary>List and detail pages: the record actions of the page's entity that the caller's roles allow, in
    /// <c>_actions</c> order (design D10); null when the caller may run none.</summary>
    public IReadOnlyList<UiRecordAction>? RecordActions { get; init; }
    /// <summary>Detail pages: the field of the entity's first state machine with its values; null without one.</summary>
    public UiStateField? StateField { get; init; }
    /// <summary>Aggregate-root collections shown as nested child grids on detail and create pages.</summary>
    public IReadOnlyList<UiChildCollection>? Children { get; init; }
    /// <summary>List and report pages whose query declares parameters: one field per parameter in declaration order
    /// (<c>field</c> the name, <c>required: true</c> or absent, <c>lookup</c> for a <c>ref</c> the caller may read);
    /// null (absent) when the query has none.</summary>
    public IReadOnlyList<UiField>? Params { get; init; }
    /// <summary>Report pages: the most rows the sql query returns; null otherwise.</summary>
    public int? MaxRows { get; init; }
}

/// <summary>A record action of a list or detail page: <c>update</c>, <c>delete</c> or a command name, with its label,
/// the hints (absent when not given) and, for a command with <c>input</c>, the input form fields.</summary>
public sealed record UiRecordAction
{
    public required string Name { get; init; }
    public required UiLabel Label { get; init; }
    /// <summary><c>primary</c>, <c>neutral</c> or <c>danger</c>; null when no hint gives one.</summary>
    public string? Intent { get; init; }
    /// <summary>True to ask before running; null otherwise.</summary>
    public bool? Confirm { get; init; }
    /// <summary>True when the hint hides the button; null otherwise.</summary>
    public bool? Hidden { get; init; }
    /// <summary>Commands with <c>input</c>: the input fields as form fields; null otherwise.</summary>
    public IReadOnlyList<UiField>? Input { get; init; }
}

/// <summary>The state field drawn as progress on a detail page: its name and values in declaration order.</summary>
public sealed record UiStateField(string Field, IReadOnlyList<UiEnumValue> Values);

public sealed record UiApprovalStep(string Name, UiLabel Label);

public sealed record UiApprovalDefinition(string Name, UiLabel Label, string Entity, IReadOnlyList<UiApprovalStep> Steps)
{
    public string? DetailPage { get; init; }
}

public sealed record UiApprovals(string DataEndpoint, UiLabel Title, IReadOnlyList<UiField> Columns,
    IReadOnlyList<UiApprovalDefinition> Definitions, IReadOnlyList<UiRecordAction> Decisions,
    IReadOnlyList<UiEnumValue> Statuses);

/// <summary>The top-level <c>notifications</c> block (design D12): the page of the bell's target and the two endpoints the
/// bell calls. Null (absent) for a model without notification rules.</summary>
public sealed record UiNotifications(string Page, string UnreadEndpoint, string ReadAllEndpoint);

/// <summary>A block of a form or detail page: an optional title (null for the untitled section), field names, each
/// one in the page's fields, and its layout: <c>grid</c> (two columns) or <c>stacked</c> (one field per line).</summary>
public sealed record UiSection(UiLabel? Title, IReadOnlyList<string> Fields, string Layout = SectionLayout.Grid);

/// <summary>A named filter preset of a list page: its name, label (key <c>&lt;feature&gt;.pages.&lt;Page&gt;.views.&lt;View&gt;</c>)
/// and condition in explicit form (<see cref="ViewWhere"/>).</summary>
public sealed record UiView(string Name, UiLabel Label, JsonObject Where);

/// <summary>A navigation item: the page it opens and, for an item that names a view, the view (labelled with the
/// view's label); <see cref="View"/> is null otherwise.</summary>
public sealed record UiNavItem(UiLabel Label, string Page)
{
    public string? View { get; init; }
}

/// <summary>A navigation group: its label and the items the caller may see.</summary>
public sealed record UiNavGroup(UiLabel Label, IReadOnlyList<UiNavItem> Items)
{
    /// <summary>The declared icon name (one of the fixed vocabulary of <c>ui.schema.json</c>), or null. Null is omitted
    /// from the JSON: computed default groups and the platform Approvals group carry none, and the renderer then shows
    /// the first letter of the label. Metadata never carries CSS classes or SVG markup.</summary>
    public string? Icon { get; init; }
}

/// <summary>Body of GET /api/metadata. ModelCommit is filled in by the runtime (empty from EffectiveUi.Compute).</summary>
public sealed record UiMetadata(
    UiApp App,
    string ModelCommit,
    string StartRoute,
    IReadOnlyList<UiNavGroup> Navigation,
    IReadOnlyList<UiPage> Pages,
    UiNotifications? Notifications = null)
{
    public static JsonSerializerOptions JsonOptions { get; } = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);
}

/// <summary>Read-only rows bound to a detail record through a required reference parameter.</summary>
public sealed record UiRelatedGrid(UiLabel Title, string DataEndpoint, string Parameter, IReadOnlyList<UiField> Columns);
