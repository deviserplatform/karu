using System.Text.Json;
using System.Text.Json.Serialization;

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
    public object? Min { get; init; }
    public object? Max { get; init; }
    public int? MinLength { get; init; }
    public int? MaxLength { get; init; }
    public int? Scale { get; init; }
    public IReadOnlyList<UiEnumValue>? Values { get; init; }
    public string? Lookup { get; init; }
    public bool? Sortable { get; init; }
    /// <summary>User filters only: the operators offered for this field (<c>FilterOps.For</c>).</summary>
    public IReadOnlyList<string>? Ops { get; init; }
}

public sealed record UiAction(string Name, UiLabel Label, string Page);

public sealed record UiSort(string Field, string Dir);

public sealed record UiPage
{
    public required string Name { get; init; }
    public required string Template { get; init; }
    public required string Route { get; init; }
    public required UiLabel Title { get; init; }
    public bool IsDefault { get; init; }
    public required string Entity { get; init; }
    public required string DataEndpoint { get; init; }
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
    /// <summary>Form and detail pages: <see cref="Fields"/> grouped in order; the last section may be untitled.</summary>
    public IReadOnlyList<UiSection>? Sections { get; init; }
    /// <summary>Detail pages: the name of the entity's list page, e.g. ProductList.</summary>
    public string? ListPage { get; init; }
}

/// <summary>A block of a form or detail page: an optional title (null for the untitled section) and field names, each
/// one in the page's fields.</summary>
public sealed record UiSection(UiLabel? Title, IReadOnlyList<string> Fields);

public sealed record UiNavItem(UiLabel Label, string Page);

public sealed record UiNavGroup(UiLabel Label, IReadOnlyList<UiNavItem> Items);

/// <summary>Body of GET /api/metadata. ModelCommit is filled in by the runtime (empty from EffectiveUi.Compute).</summary>
public sealed record UiMetadata(
    UiApp App,
    string ModelCommit,
    string StartRoute,
    IReadOnlyList<UiNavGroup> Navigation,
    IReadOnlyList<UiPage> Pages)
{
    public static JsonSerializerOptions JsonOptions { get; } = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);
}
