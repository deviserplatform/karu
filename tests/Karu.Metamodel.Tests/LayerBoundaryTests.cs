using System.Reflection;
using Karu.Metamodel;
using Karu.Metamodel.Infra;
using Karu.Metamodel.Ui;

namespace Karu.Metamodel.Tests;

/// <summary>The application model never references the UI or infrastructure models: no public member of a type in
/// namespace Karu.Metamodel (outside Karu.Metamodel.Ui and Karu.Metamodel.Infra) may use a Karu.Metamodel.Ui or
/// Karu.Metamodel.Infra type.</summary>
public class LayerBoundaryTests
{
    const string UiNamespace = "Karu.Metamodel.Ui";
    const string InfraNamespace = "Karu.Metamodel.Infra";

    static bool In(Type t, string ns) => t.Namespace == ns || (t.Namespace?.StartsWith(ns + ".") ?? false);

    /// <summary>A type of the UI or infrastructure model, which the application model must not use.</summary>
    static bool IsUi(Type t) => In(t, UiNamespace) || In(t, InfraNamespace);

    static bool UsesUi(Type t)
    {
        if (t.IsByRef || t.IsArray || t.IsPointer) return UsesUi(t.GetElementType()!);
        if (IsUi(t)) return true;
        return t.IsGenericType && t.GetGenericArguments().Any(UsesUi);
    }

    /// <summary>Every public member of <paramref name="types"/> that uses a UI or infrastructure type, as
    /// "Type.Member".</summary>
    public static List<string> Violations(IEnumerable<Type> types)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var found = new List<string>();
        foreach (var type in types.Where(t => !IsUi(t)))
        {
            foreach (var p in type.GetProperties(flags))
                if (UsesUi(p.PropertyType)) found.Add($"{type.Name}.{p.Name}");
            foreach (var f in type.GetFields(flags))
                if (UsesUi(f.FieldType)) found.Add($"{type.Name}.{f.Name}");
            foreach (var c in type.GetConstructors(flags))
                foreach (var prm in c.GetParameters().Where(prm => UsesUi(prm.ParameterType)))
                    found.Add($"{type.Name}..ctor({prm.Name})");
            foreach (var m in type.GetMethods(flags).Where(m => !m.IsSpecialName))
            {
                if (UsesUi(m.ReturnType)) found.Add($"{type.Name}.{m.Name} (returns)");
                foreach (var prm in m.GetParameters().Where(prm => UsesUi(prm.ParameterType)))
                    found.Add($"{type.Name}.{m.Name}({prm.Name})");
            }
            if (type.BaseType != null && UsesUi(type.BaseType)) found.Add($"{type.Name} (base type)");
            foreach (var i in type.GetInterfaces().Where(UsesUi)) found.Add($"{type.Name} (implements {i.Name})");
        }
        return found;
    }

    static IEnumerable<Type> ApplicationTypes() =>
        typeof(AppModel).Assembly.GetTypes().Where(t => t.Namespace == "Karu.Metamodel");

    [Fact]
    public void Application_metamodel_does_not_reference_ui_types()
    {
        var types = ApplicationTypes().ToList();
        Assert.Contains(typeof(AppModel), types);
        Assert.Contains(typeof(QueryDef), types);
        var found = Violations(types);
        Assert.True(found.Count == 0, "application metamodel uses UI or infrastructure types: " + string.Join(", ", found));
    }

    [Fact]
    public void Port_types_belong_to_the_application_model_and_bindings_to_the_infrastructure_model()
    {
        var all = typeof(AppModel).Assembly.GetTypes().Where(t => t.IsPublic).ToDictionary(t => t.Name, t => t.Namespace);
        foreach (var name in new[] { "PortDef", "PortOperationDef", "PortFieldDef" }) Assert.Equal("Karu.Metamodel", all[name]);
        foreach (var name in new[] { "ConnectorBindingDef", "PortBindingDef", "SettingRefDef", "SettingSource" }) Assert.Equal(InfraNamespace, all[name]);
        foreach (var name in new[] { "JobBindingDef", "JobDef", "JobContractDef" }) Assert.Equal(InfraNamespace, all[name]);
        var violations = Violations(ApplicationTypes());
        Assert.DoesNotContain(violations, v => v.StartsWith("AppModel") || v.StartsWith("FeatureDef") || v.StartsWith("Port") || v.StartsWith("ContractDef"));
    }

    [Fact]
    public void Identity_types_live_in_the_infra_namespace()
    {
        var infra = typeof(AppModel).Assembly.GetTypes().Where(t => t.Namespace == InfraNamespace && t.IsPublic).Select(t => t.Name).ToHashSet();
        foreach (var name in new[] { "IdentityDef", "DevUserDef", "NotificationBindingDef", "ChannelBindingDef",
            "ConnectorBindingDef", "PortBindingDef", "SettingRefDef", "SettingSource", "JobBindingDef", "JobDef", "JobContractDef", "IdentityProviderDef" })
            Assert.Contains(name, infra);
    }

    [Fact]
    public void The_identity_provider_stays_off_the_application_model()
    {
        var all = typeof(AppModel).Assembly.GetTypes().Where(t => t.IsPublic).ToDictionary(t => t.Name, t => t.Namespace);
        Assert.Equal(InfraNamespace, all["IdentityProviderDef"]);
        Assert.DoesNotContain(Violations(ApplicationTypes()), v => v.Contains("IdentityProvider") || v.StartsWith("AppModel") || v.StartsWith("Caller"));
        Assert.DoesNotContain(typeof(AppModel).GetProperties(), p => p.PropertyType.Name.Contains("Identity"));
        Assert.DoesNotContain(typeof(AppModel).GetConstructors().SelectMany(c => c.GetParameters()), p => p.ParameterType.Name.Contains("Identity"));
    }

    [Fact]
    public void Ui_types_live_in_the_metamodel_assembly()
    {
        var ui = typeof(AppModel).Assembly.GetTypes().Where(t => t.Namespace == UiNamespace && t.IsPublic).Select(t => t.Name).ToHashSet();
        foreach (var name in new[] { "UiOverrides", "FeatureUi", "PageDef", "PageTemplate", "GridDef", "FormDef", "SectionDef", "NavGroupDef", "NavItemDef" })
            Assert.Contains(name, ui);
    }

    // Planted violations: each kind of public member that the guard must catch.
    public sealed class PlantedProperty { public PageDef? Page { get; init; } }
    public sealed class PlantedList { public IReadOnlyList<NavItemDef> Items { get; init; } = []; }
    public sealed class PlantedConstructor { public PlantedConstructor(UiOverrides ui) { _ = ui; } }
    public sealed class PlantedMethod { public PageTemplate? Template() => null; public void Use(GridDef[] grids) { _ = grids; } }
    public sealed class Clean { public string Name { get; init; } = ""; public AppModel? Model() => null; }
    // Planted infrastructure violations.
    public sealed class PlantedIdentity { public IdentityDef? Identity { get; init; } }
    public sealed class PlantedBinding { public NotificationBindingDef? Binding { get; init; } public PlantedBinding(IReadOnlyList<ChannelBindingDef> channels) { _ = channels; } }
    public sealed class PlantedConnectors { public ConnectorBindingDef? Binding { get; init; } public PortBindingDef? Find(string port) { _ = port; return null; } public PlantedConnectors(SettingRefDef[] settings) { _ = settings; } }
    public sealed class PlantedJobs { public JobBindingDef? Binding { get; init; } public JobDef? Find(string job) { _ = job; return null; } public PlantedJobs(IReadOnlyList<JobContractDef> contracts) { _ = contracts; } }
    public sealed class PlantedProvider { public IdentityProviderDef? Provider { get; init; } public PlantedProvider(IdentityProviderDef provider) { _ = provider; } }
    public sealed class PlantedDevUsers { public PlantedDevUsers(IReadOnlyList<DevUserDef> users) { _ = users; } public DevUserDef? Find(string name) => null; }

    [Fact]
    public void Guard_detects_a_planted_violation()
    {
        Assert.Equal(["PlantedProperty.Page"], Violations([typeof(PlantedProperty)]));
        Assert.Equal(["PlantedList.Items"], Violations([typeof(PlantedList)]));
        Assert.Equal(["PlantedConstructor..ctor(ui)"], Violations([typeof(PlantedConstructor)]));
        Assert.Equal(["PlantedMethod.Template (returns)", "PlantedMethod.Use(grids)"], Violations([typeof(PlantedMethod)]).Order().ToList());
        Assert.Empty(Violations([typeof(Clean)]));
        Assert.Equal(["PlantedIdentity.Identity"], Violations([typeof(PlantedIdentity)]));
        Assert.Equal(["PlantedBinding..ctor(channels)", "PlantedBinding.Binding"], Violations([typeof(PlantedBinding)]).Order(StringComparer.Ordinal).ToList());
        Assert.Equal(["PlantedConnectors..ctor(settings)", "PlantedConnectors.Binding", "PlantedConnectors.Find (returns)"],
            Violations([typeof(PlantedConnectors)]).Order(StringComparer.Ordinal).ToList());
        Assert.Equal(["PlantedJobs..ctor(contracts)", "PlantedJobs.Binding", "PlantedJobs.Find (returns)"],
            Violations([typeof(PlantedJobs)]).Order(StringComparer.Ordinal).ToList());
        Assert.Equal(["PlantedProvider..ctor(provider)", "PlantedProvider.Provider"], Violations([typeof(PlantedProvider)]).Order(StringComparer.Ordinal).ToList());
        Assert.Equal(["PlantedDevUsers..ctor(users)", "PlantedDevUsers.Find (returns)"], Violations([typeof(PlantedDevUsers)]).Order().ToList());
    }
}
