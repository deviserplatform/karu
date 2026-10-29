using System.Globalization;
using Karu.Metamodel;

namespace Karu.Ui;

/// <summary>Computes the default UI (list and create pages, navigation) from the application model. Pure, no I/O.</summary>
public static class DefaultUi
{
    public static UiMetadata Compute(AppModel model)
    {
        var pages = new List<UiPage>();
        var groups = new List<UiNavGroup>();
        string? startRoute = null;

        foreach (var feature in model.Features)
        {
            var items = new List<UiNavItem>();
            foreach (var entity in feature.Entities)
            {
                var (list, create) = EntityPages(model, entity);
                pages.Add(list);
                pages.Add(create);
                items.Add(new UiNavItem(list.Title, list.Name));
                startRoute ??= list.Route;
            }
            if (items.Count > 0)
                groups.Add(new UiNavGroup(new UiLabel($"{feature.Name}.label", feature.Qualifier), items));
        }

        return new UiMetadata(
            new UiApp(model.Name, new UiLabel("app.label", model.Label)),
            ModelCommit: "",
            startRoute ?? "",
            groups,
            pages);
    }

    private static (UiPage List, UiPage Create) EntityPages(AppModel model, EntityDef entity)
    {
        var feature = entity.Feature;
        var route = $"{feature}/{Naming.KebabCase(entity.Name)}";
        var listName = $"{entity.Name}List";
        var createName = $"{entity.Name}Create";
        var qualified = $"{feature}/{entity.Name}";
        var endpoint = $"/api/data/{qualified}";
        var shown = entity.Fields.Where(f => !f.IsPlatform).ToList();

        var listTitle = new UiLabel($"{feature}.pages.{listName}", Naming.Plural(entity.Label.Text));
        var createText = $"New {LowerFirst(entity.Label.Text)}";

        var list = new UiPage
        {
            Name = listName,
            Template = "list",
            Route = route,
            Title = listTitle,
            IsDefault = true,
            Entity = qualified,
            DataEndpoint = endpoint,
            DefaultSort = new UiSort("id", "asc"),
            Actions = [new UiAction("create", new UiLabel($"{feature}.actions.create", createText), createName)],
            Columns = shown.Select(f => Map(model, f, column: true)).ToList(),
        };
        var create = new UiPage
        {
            Name = createName,
            Template = "form",
            Route = $"{route}/new",
            Title = new UiLabel($"{feature}.pages.{createName}", createText),
            IsDefault = true,
            Entity = qualified,
            DataEndpoint = endpoint,
            Fields = shown.Select(f => Map(model, f, column: false)).ToList(),
        };
        return (list, create);
    }

    private static UiField Map(AppModel model, FieldDef f, bool column)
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
        var field = new UiField
        {
            Field = f.Name,
            Label = ToUi(f.Label),
            Type = type,
            Scale = f.Type == FieldType.Decimal ? f.Scale : null,
            Values = values,
        };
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
