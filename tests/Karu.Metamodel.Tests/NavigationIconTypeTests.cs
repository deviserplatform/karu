using System.Reflection;
using Karu.Metamodel.Ui;

namespace Karu.Metamodel.Tests;

/// <summary>The optional icon of <see cref="NavGroupDef"/> (add-backoffice-shell group 2, spec metamodel "Optional icon in
/// UI navigation structures"): init-only, null by default, constructor unchanged, kept out of the application model.</summary>
public class NavigationIconTypeTests
{
    static readonly NavItemDef[] Items = [new("catalogue", "ProductList")];

    [Fact]
    public void Old_constructor_gives_no_icon_and_keeps_label_and_items()
    {
        var group = new NavGroupDef("Catalogue", Items);
        Assert.Null(group.Icon);
        Assert.Equal("Catalogue", group.Label);
        Assert.Same(Items, group.Items);
    }

    [Fact]
    public void Icon_is_an_optional_init_only_string_independent_of_label_and_items()
    {
        var group = new NavGroupDef("Catalogue", Items) { Icon = "package" };
        Assert.Equal("package", group.Icon);
        var property = typeof(NavGroupDef).GetProperty(nameof(NavGroupDef.Icon))!;
        Assert.Equal(typeof(string), property.PropertyType);
        Assert.True(property.SetMethod!.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(System.Runtime.CompilerServices.IsExternalInit)));
        Assert.Equal(NullabilityState.Nullable, new NullabilityInfoContext().Create(property).WriteState);
        // A copy with another label keeps it; a copy with another icon keeps label and items.
        Assert.Equal("package", (group with { Label = "Other" }).Icon);
        var changed = group with { Icon = "truck" };
        Assert.Equal(("Catalogue", "truck"), (changed.Label, changed.Icon));
        Assert.Same(Items, changed.Items);
    }

    [Fact]
    public void Positional_constructor_is_unchanged()
    {
        var constructor = Assert.Single(typeof(NavGroupDef).GetConstructors(), c => c.GetParameters().Length == 2);
        Assert.Equal(["Label", "Items"], constructor.GetParameters().Select(p => p.Name));
        Assert.DoesNotContain(typeof(NavGroupDef).GetConstructors(), c => c.GetParameters().Any(p => p.Name == "Icon"));
    }

    [Fact]
    public void Equality_includes_the_icon()
    {
        Assert.Equal(new NavGroupDef("A", Items) { Icon = "users" }, new NavGroupDef("A", Items) { Icon = "users" });
        Assert.NotEqual(new NavGroupDef("A", Items) { Icon = "users" }, new NavGroupDef("A", Items));
    }

    [Fact]
    public void No_application_metamodel_type_mentions_an_icon_or_theme_or_uses_ui_types()
    {
        var application = typeof(AppModel).Assembly.GetTypes().Where(t => t.Namespace == "Karu.Metamodel").ToList();
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var members = application.SelectMany(t => t.GetMembers(all).Select(m => $"{t.Name}.{m.Name}")).ToList();
        Assert.DoesNotContain(members, m => m.Contains("Icon", StringComparison.OrdinalIgnoreCase) || m.Contains("Theme", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(LayerBoundaryTests.Violations(application));
    }

    [Fact]
    public void Nav_group_def_lives_with_the_ui_overrides_and_an_application_type_exposing_it_would_be_caught()
    {
        Assert.Equal("Karu.Metamodel.Ui", typeof(NavGroupDef).Namespace);
        Assert.Equal(["PlantedGroup.Group"], LayerBoundaryTests.Violations([typeof(PlantedGroup)]));
    }

    public sealed class PlantedGroup { public NavGroupDef? Group { get; init; } }
}
