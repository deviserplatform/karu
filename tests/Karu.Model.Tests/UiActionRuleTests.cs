using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>Action hints name commands of their feature (KARU406, add-commands-and-state-machines group 6): one test
/// per ui-overrides scenario, on temporary copies of the cmd-lifecycle and cmd-several-sources fixtures.</summary>
public class UiActionRuleTests
{
    const string CatalogueUi = "features/catalogue/catalogue.ui.yaml";
    const string CatalogueApp = "features/catalogue/catalogue.app.yaml";
    const string OrdersUi = "features/orders/orders.ui.yaml";

    /// <summary>A temporary copy of <paramref name="fixture"/> with extra or replaced files (relative path to text).</summary>
    sealed class TempModel : IDisposable
    {
        public string Dir { get; } = Path.Combine(Path.GetTempPath(), "karu-ui-actions-" + Guid.NewGuid().ToString("N"));

        public TempModel(string fixture, params (string Path, string Text)[] files)
        {
            var from = Path.Combine(TestPaths.Fixtures, fixture);
            foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(from, file);
                if (rel is "expected.txt") continue;
                var to = Path.Combine(Dir, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(file, to);
            }
            foreach (var (rel, text) in files) File.WriteAllText(Path.Combine(Dir, rel), text);
        }

        public string Text(string rel) => File.ReadAllText(Path.Combine(Dir, rel)).Replace("\r\n", "\n");

        public LoadedModel Load() => ModelLoader.Load(Dir);

        public void Dispose()
        {
            try { Directory.Delete(Dir, recursive: true); } catch (IOException) { }
        }
    }

    static (int Line, int Col) At(string text, string token)
    {
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
            if (lines[i].IndexOf(token, StringComparison.Ordinal) is var col and >= 0) return (i + 1, col + 1);
        throw new ArgumentException($"'{token}' not found");
    }

    static Diagnostic SingleError(TempModel m, string file, string token)
    {
        var d = Assert.Single(m.Load().Diagnostics);
        Assert.Equal((Severity.Error, file, Codes.UiActionUnresolved), (d.Severity, d.File, d.Code));
        Assert.Equal(At(m.Text(file), token), (d.Line, d.Col));
        return d;
    }

    [Fact]
    public void Catalogue_hints_load()
    {
        using var m = new TempModel("cmd-lifecycle", (CatalogueUi, """
            actions:
              PublishProduct: { intent: primary }
              DiscontinueProduct: { intent: danger, confirm: true }
            """));
        Assert.Empty(m.Load().Diagnostics);
        var built = MetamodelBuilder.Build(m.Dir);
        Assert.Equal(["PublishProduct", "DiscontinueProduct"], built.Ui.For("catalogue").Actions.Select(a => a.Command));
    }

    [Fact]
    public void Misspelt_command()
    {
        using var m = new TempModel("cmd-lifecycle", (CatalogueUi, "actions:\n  PublishProdct: { intent: primary }\n"));
        var d = SingleError(m, CatalogueUi, "PublishProdct");
        Assert.Equal("action hint 'PublishProdct' names no command of feature 'Catalogue'; did you mean 'PublishProduct'?", d.Message);
    }

    [Fact]
    public void Unknown_command_lists_the_commands()
    {
        using var m = new TempModel("cmd-lifecycle", (CatalogueUi, "actions:\n  ApproveProduct: { intent: primary }\n"));
        var d = SingleError(m, CatalogueUi, "ApproveProduct");
        Assert.Equal("action hint 'ApproveProduct' names no command of feature 'Catalogue'. Commands: PublishProduct, DiscontinueProduct", d.Message);
    }

    [Fact]
    public void Hint_on_an_entity_says_so()
    {
        using var m = new TempModel("cmd-lifecycle", (CatalogueUi, "actions:\n  Brand: { hidden: true }\n"));
        var d = SingleError(m, CatalogueUi, "Brand");
        Assert.StartsWith("action hint 'Brand' names an entity, not a command of feature 'Catalogue'", d.Message);
    }

    [Fact]
    public void Hint_on_an_explicit_delete()
    {
        using var m = new TempModel("cmd-several-sources", (OrdersUi, "actions:\n  DeleteOrder: { intent: danger, confirm: true }\n"));
        Assert.Empty(m.Load().Diagnostics);
        var built = MetamodelBuilder.Build(m.Dir);
        Assert.Equal(new Metamodel.Ui.ActionHintDef("DeleteOrder", "danger", true, false), built.Ui.For("orders").FindAction("DeleteOrder"));
    }

    [Fact]
    public void Hints_are_not_checked_while_the_application_file_has_errors()
    {
        using var m = new TempModel("cmd-lifecycle",
            (CatalogueUi, "actions:\n  PublishProdct: { intent: primary }\n"));
        File.WriteAllText(Path.Combine(m.Dir, CatalogueApp), m.Text(CatalogueApp).Replace("PublishProduct:     [Manager]", "PublishProduct:     [Buyer]"));
        var loaded = m.Load();
        Assert.Contains(loaded.Diagnostics, d => d.Code == Codes.UndeclaredRole);
        Assert.DoesNotContain(loaded.Diagnostics, d => d.Code == Codes.UiActionUnresolved);
    }

    [Fact]
    public void Hints_are_checked_even_when_the_rest_of_the_ui_file_has_errors()
    {
        using var m = new TempModel("cmd-lifecycle",
            (CatalogueUi, "pages:\n  ProductList: { template: kanban }\nactions:\n  PublishProdct: { intent: primary }\n"));
        var loaded = m.Load();
        Assert.Contains(loaded.Diagnostics, d => d.Code == Codes.NotAllowedValue);
        Assert.Single(loaded.Diagnostics, d => d.Code == Codes.UiActionUnresolved);
    }
}
