using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>Loading and building infra/identity.yaml and the <c>actions</c> hints of a UI file
/// (add-commands-and-state-machines group 2). Exact locations of the identity-* fixtures are also pinned by their
/// expected.txt; these tests pin codes, positions and wording.</summary>
public class IdentityLoadingTests
{
    const string IdentityFile = "infra/identity.yaml";
    const string UiFile = "features/catalogue/catalogue.ui.yaml";
    const string AppFile = "features/catalogue/catalogue.app.yaml";

    static string Fixture(string name) => Path.Combine(TestPaths.Fixtures, name);

    static LoadedModel Load(string fixture) => ModelLoader.Load(Fixture(fixture));

    /// <summary>A temporary copy of the ui-catalogue fixture whose UI file is <paramref name="ui"/> and, when given, whose
    /// catalogue application file is <paramref name="app"/>.</summary>
    sealed class TempUi : IDisposable
    {
        public string Dir { get; } = Path.Combine(Path.GetTempPath(), "karu-identity-" + Guid.NewGuid().ToString("N"));

        public TempUi(string ui, string? app = null)
        {
            var from = Fixture("ui-catalogue");
            foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(from, file);
                if (rel is "expected.txt") continue;
                var to = Path.Combine(Dir, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(file, to);
            }
            File.WriteAllText(Path.Combine(Dir, UiFile), ui);
            if (app != null) File.WriteAllText(Path.Combine(Dir, AppFile), app);
        }

        public void Dispose() => Directory.Delete(Dir, recursive: true);
    }

    [Theory]
    [InlineData("identity-provider", 1, 1, Codes.UnknownKey,
        "unknown key 'provider' at the top level of the file. Allowed keys: devIdentity")]
    [InlineData("identity-user-without-roles", 3, 7, Codes.MissingRequired,
        "missing required key 'roles' in dev user 1")]
    [InlineData("identity-unknown-user-key", 3, 42, Codes.UnknownKey,
        "unknown key 'password' in dev user 1. Allowed keys: name, roles")]
    public void Identity_schema_errors_are_placed_at_the_offending_key_or_user(string fixture, int line, int col, string code, string message)
    {
        var d = Assert.Single(Load(fixture).Diagnostics);
        Assert.Equal(Severity.Error, d.Severity);
        Assert.Equal(IdentityFile, d.File);
        Assert.Equal((line, col), (d.Line, d.Col));
        Assert.Equal(code, d.Code);
        Assert.Equal(message, d.Message);
    }

    [Theory]
    [InlineData("actions:\n  PublishProduct: { intent: primary, placement: header }\n", 2, 38, Codes.UnknownKey,
        "unknown key 'placement' in action hint 'PublishProduct'. Allowed keys: intent, confirm, hidden")]
    [InlineData("actions:\n  PublishProduct: { intent: loud }\n", 2, 29, Codes.NotAllowedValue,
        "'loud' is not allowed as 'intent' in action hint 'PublishProduct'. Use one of: primary, neutral, danger")]
    public void Hint_schema_errors_are_placed_at_the_offending_key_or_value(string ui, int line, int col, string code, string message)
    {
        using var temp = new TempUi(ui);
        var loaded = ModelLoader.Load(temp.Dir);
        // Later rules (KARU406) may add diagnostics for the unresolved command; the schema error must be among them.
        var d = Assert.Single(loaded.Diagnostics, x => x.Code == code);
        Assert.Equal(Severity.Error, d.Severity);
        Assert.Equal(UiFile, d.File);
        Assert.Equal((line, col), (d.Line, d.Col));
        Assert.Equal(message, d.Message);
    }

    [Fact]
    public void Identity_file_is_loaded_and_validated_when_present()
    {
        var loaded = Load("identity-pilot");
        Assert.Empty(loaded.Diagnostics);
        Assert.NotNull(loaded.Identity);
        Assert.Equal(IdentityFile, loaded.Identity!.Path);
    }

    [Fact]
    public void A_model_without_the_identity_file_loads_and_has_no_identity()
    {
        var loaded = Load("valid");
        Assert.Empty(loaded.Diagnostics);
        Assert.Null(loaded.Identity);

        var built = MetamodelBuilder.Build(loaded);
        Assert.False(built.HasErrors);
        Assert.NotNull(built.Model);
        Assert.Null(built.Identity);
    }

    [Fact]
    public void Pilot_dev_users_are_built_beside_the_application_model()
    {
        var built = MetamodelBuilder.Build(Fixture("identity-pilot"));
        Assert.Empty(built.Diagnostics);
        var identity = Assert.IsType<Metamodel.Infra.IdentityDef>(built.Identity);
        Assert.Equal(["sales.dev", "warehouse.dev", "support.dev", "manager.dev", "finance.dev", "admin.dev"],
            identity.DevUsers.Select(u => u.Name));
        Assert.Equal(["Manager", "Sales"], identity.FindDevUser("manager.dev")!.Roles);
        Assert.Equal(["Admin", "Manager"], identity.FindDevUser("admin.dev")!.Roles);
        Assert.Null(identity.FindDevUser("nobody.dev"));
    }

    [Fact]
    public void A_failed_build_has_no_identity()
    {
        var built = MetamodelBuilder.Build(Fixture("identity-user-without-roles"));
        Assert.True(built.HasErrors);
        Assert.Null(built.Model);
        Assert.Null(built.Identity);
    }

    [Fact]
    public void Action_hints_are_built_in_file_order_with_defaults()
    {
        using var temp = new TempUi("""
            actions:
              PublishProduct: { intent: primary }
              DiscontinueProduct: { intent: danger, confirm: true }
              ArchiveProduct: { hidden: true }
            """, """
            entities:
              Product:
                fields:
                  name:   { type: string, required: true, max: 200 }
                  status: { type: enum, required: true, values: [Draft, Active, Discontinued], default: Draft }

            stateMachines:
              Product.status:
                Draft:  [Active]
                Active: [Discontinued]

            commands:
              PublishProduct:
                on: Product
                transition: { from: Draft, to: Active }
              DiscontinueProduct:
                on: Product
                transition: { from: Active, to: Discontinued }
              ArchiveProduct:
                on: Product
                kind: delete
            """);
        // Each hint names a command of the feature (KARU406); ArchiveProduct is an explicit standard command.
        var built = MetamodelBuilder.Build(temp.Dir);
        Assert.Empty(built.Diagnostics);
        var ui = built.Ui.For("catalogue");
        Assert.Equal(
            [
                new Metamodel.Ui.ActionHintDef("PublishProduct", "primary", false, false),
                new Metamodel.Ui.ActionHintDef("DiscontinueProduct", "danger", true, false),
                new Metamodel.Ui.ActionHintDef("ArchiveProduct", null, false, true),
            ],
            ui.Actions);
        Assert.Equal("danger", ui.FindAction("DiscontinueProduct")!.Intent);
        Assert.Null(ui.FindAction("Missing"));
    }

    [Fact]
    public void A_ui_file_without_actions_has_no_hints()
    {
        var built = MetamodelBuilder.Build(Fixture("ui-catalogue"));
        Assert.False(built.HasErrors);
        Assert.Empty(built.Ui.For("catalogue").Actions);
        Assert.Empty(built.Ui.For("nofeature").Actions);
    }
}
