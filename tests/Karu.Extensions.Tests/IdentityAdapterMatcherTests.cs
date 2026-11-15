using Karu.Extensions.Sdk;
using Karu.Metamodel;
using Karu.Metamodel.Infra;
using Karu.Model;
using Karu.Model.Diagnostics;
using Karu.Model.Extensions;

namespace Karu.Extensions.Tests;

/// <summary>Binding <c>claimMapping</c> of <c>infra/identity.yaml</c> to the classes of the <c>identity</c> fixture, through the
/// matcher and the loader (add-oidc-sign-in design D4/D5, tasks 6.1 and 6.2). Whole diagnostic sets are compared.</summary>
public sealed class IdentityAdapterMatcherTests : IDisposable
{
    static string Identity => Path.Combine(Fixture.Root, "identity");
    readonly Fixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    const string Lookups = "provider:\n  kind: oidc\n  authority: { setting: \"Identity:Authority\" }\n  clientId: { setting: \"Identity:ClientId\" }\n"
        + "  clientSecret: { secret: KARU_OIDC_CLIENT_SECRET }\n";

    /// <summary>A temp copy of the fixture whose provider names <paramref name="claimMapping"/> (value at 6:17).</summary>
    string Variant(string claimMapping) => WithIdentity(Lookups + "  claimMapping: " + claimMapping + "\n");

    string WithIdentity(string yaml)
    {
        var copy = _fixture.Copy(Identity);
        File.WriteAllText(Path.Combine(copy, "infra", "identity.yaml"), yaml);
        return copy;
    }

    static ExtensionLoadResult Load(string folder)
    {
        var loaded = ModelLoader.Load(folder);
        Assert.Empty(loaded.Diagnostics);
        var built = MetamodelBuilder.Build(loaded);
        return ExtensionLoader.Load(loaded, built.Model!, built.Notifications, built.Connectors, built.Jobs, built.Identity);
    }

    static List<string> Lines(ExtensionLoadResult r) => r.Diagnostics.Select(d => d.ToString()).ToList();

    static string Error(string message) => "infra/identity.yaml:6:17: error KARU934: " + message;

    static readonly Lazy<ExtensionAssembly[]> Assemblies = new(() =>
        [ExtensionAssemblyLoader.Load(Fixture.DebugDll(Identity, "Identity.Extensions")), ExtensionAssemblyLoader.Load(Fixture.DebugDll(Identity, "Identity2.Extensions"))]);

    static IdentityDef Def(string? claimMapping) => new([], new IdentityProviderDef(
        new SettingRefDef("authority", SettingSource.Setting, "Identity:Authority"), new SettingRefDef("clientId", SettingSource.Setting, "Identity:ClientId"),
        new SettingRefDef("clientSecret", SettingSource.Secret, "KARU_OIDC_CLIENT_SECRET"), IdentityProviderDef.DefaultScopes,
        IdentityProviderDef.DefaultRolesClaim, IdentityProviderDef.DefaultNameClaim, claimMapping));

    // --- the good case ---

    [Fact]
    public void The_fixture_binds_its_adapter_and_exposes_one_instance()
    {
        var result = Load(Identity);
        Assert.Empty(result.Diagnostics);
        Assert.False(result.HasErrors);
        var adapter = Assert.IsType<Karu.Extensions.Sdk.IdentityAdapter>(result.IdentityAdapter, exactMatch: false);
        Assert.Equal("Identity.Extensions.MapGroups", adapter.GetType().FullName);
        var mapped = adapter.Map(new IdentityClaims("https://idp.example", "sub-1", [new IdentityClaim("groups", "g-42")], ["Manager"]));
        Assert.Equal(["Manager"], mapped.Roles);
    }

    [Fact]
    public void A_provider_without_claimMapping_and_a_model_without_a_provider_need_no_assembly()
    {
        Assert.Null(IdentityAdapterMatcher.Match(Def(null), []).Adapter);
        Assert.Empty(IdentityAdapterMatcher.Match(Def(null), []).Problems);
        Assert.Empty(IdentityAdapterMatcher.Match(null, []).Problems);
        Assert.Empty(IdentityAdapterMatcher.Match(new IdentityDef([]), []).Problems);

        var noMapping = WithIdentity(Lookups);
        Directory.Delete(Path.Combine(noMapping, "extensions"), true);
        var withProvider = Load(noMapping);
        Assert.Empty(withProvider.Diagnostics);
        Assert.Null(withProvider.IdentityAdapter);

        var noProvider = WithIdentity("devIdentity: { users: [{ name: manager.dev, roles: [Manager] }] }\n");
        Directory.Delete(Path.Combine(noProvider, "extensions"), true);
        var result = Load(noProvider);
        Assert.Empty(result.Diagnostics);
        Assert.Null(result.IdentityAdapter);
    }

    [Fact]
    public void Adapter_classes_raise_no_KARU908_KARU916_or_KARU920()
    {
        var result = Load(Identity);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code is Codes.UnusedContract or Codes.UnusableImplementation or "KARU916" or "KARU920");
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void Older_overloads_ignore_the_identity_and_leave_IdentityAdapter_null()
    {
        var loaded = ModelLoader.Load(Identity);
        var built = MetamodelBuilder.Build(loaded);
        foreach (var result in new[]
        {
            ExtensionLoader.Load(loaded, built.Model!),
            ExtensionLoader.Load(loaded, built.Model!, built.Notifications),
            ExtensionLoader.Load(loaded, built.Model!, built.Notifications, built.Connectors),
            ExtensionLoader.Load(loaded, built.Model!, built.Notifications, built.Connectors, built.Jobs),
        })
        {
            Assert.Empty(result.Diagnostics);
            Assert.Null(result.IdentityAdapter);
        }
    }

    [Fact]
    public void A_missing_class_is_not_reported_while_a_project_is_not_built()
    {
        var copy = Variant("MapGrups");
        Directory.Delete(Path.Combine(copy, "extensions", "Identity2.Extensions", "bin"), true);
        var result = Load(copy);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == Codes.IdentityAdapterClass);
        Assert.Contains(result.Diagnostics, d => d.Code == Codes.ExtensionNotBuilt);
        Assert.Empty(IdentityAdapterMatcher.Match(Def("Nothing"), Assemblies.Value, requireAll: false).Problems);
    }

    [Fact]
    public void A_problem_leaves_IdentityAdapter_and_Invoker_empty()
    {
        var result = Load(Variant("AbstractMapper"));
        Assert.True(result.HasErrors);
        Assert.Null(result.IdentityAdapter);
        Assert.Null(result.Invoker);
    }

    // --- the problems, with positions in infra/identity.yaml ---

    [Fact]
    public void A_missing_class_is_KARU934_at_claimMapping_with_a_suggestion()
    {
        var result = Load(Variant("MapGrups"));
        Assert.Equal([Error("No class MapGrups deriving from IdentityAdapter is in the extension projects. Did you mean 'MapGroups'?")], Lines(result));
        var problem = Assert.Single(IdentityAdapterMatcher.Match(Def("MapGrups"), Assemblies.Value).Problems);
        Assert.Equal(IdentityAdapterProblemKind.Missing, problem.Kind);
    }

    [Fact]
    public void A_missing_class_without_a_close_name_has_no_suggestion()
    {
        var result = Load(Variant("Qwertyuiop"));
        Assert.Equal([Error("No class Qwertyuiop deriving from IdentityAdapter is in the extension projects.")], Lines(result));
    }

    [Fact]
    public void A_class_not_deriving_from_IdentityAdapter_is_missing()
    {
        var result = Load(Variant("NotAMapper"));
        var line = Assert.Single(Lines(result));
        Assert.StartsWith(Error("No class NotAMapper deriving from IdentityAdapter is in the extension projects."), line);
    }

    [Fact]
    public void Two_classes_with_the_name_name_both_projects()
    {
        var result = Load(Variant("SharedMapper"));
        Assert.Equal([Error("Classes named SharedMapper deriving from IdentityAdapter are in Identity.Extensions and Identity2.Extensions; keep one.")], Lines(result));
        Assert.Equal(IdentityAdapterProblemKind.Ambiguous, Assert.Single(IdentityAdapterMatcher.Match(Def("SharedMapper"), Assemblies.Value).Problems).Kind);
    }

    [Theory]
    [InlineData("AbstractMapper")]
    [InlineData("HiddenMapper")]
    [InlineData("NoDefaultConstructorMapper")]
    public void An_unusable_class_is_KARU934_with_the_shape_message(string name)
    {
        var result = Load(Variant(name));
        Assert.Equal([Error($"{name} must be public and not abstract, with a public parameterless constructor.")], Lines(result));
        Assert.Equal(IdentityAdapterProblemKind.Unusable, Assert.Single(IdentityAdapterMatcher.Match(Def(name), Assemblies.Value).Problems).Kind);
    }

    [Fact]
    public void A_throwing_constructor_is_KARU934_with_its_exception_type_and_message()
    {
        var result = Load(Variant("ThrowingMapper"));
        Assert.Equal([Error("The constructor of ThrowingMapper threw InvalidOperationException: The mapper cannot start.")], Lines(result));
        Assert.Equal(IdentityAdapterProblemKind.Throws, Assert.Single(IdentityAdapterMatcher.Match(Def("ThrowingMapper"), Assemblies.Value).Problems).Kind);
    }
}
