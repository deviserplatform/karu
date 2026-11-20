using Karu.Model.Diagnostics;
using Karu.Model.Scenarios;
using Karu.Model.Yaml;

namespace Karu.Model.Tests;

public class ScenarioLoadingTests
{
    internal sealed class ModelFolder : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "karu-scenario-loading-" + Guid.NewGuid().ToString("N"));
        public ModelFolder()
        {
            Directory.CreateDirectory(Path.Combine(Root, "features", "catalogue"));
            Directory.CreateDirectory(Path.Combine(Root, "infra"));
            File.WriteAllText(Path.Combine(Root, "app.yaml"), "schemaVersion: 1\nname: Examples\nfeatures: [catalogue]\n");
            File.WriteAllText(Path.Combine(Root, "features", "catalogue", "catalogue.app.yaml"), "entities:\n  Product:\n    fields:\n      sku: { type: string, unique: true }\n");
            File.WriteAllText(Path.Combine(Root, "infra", "datasources.yaml"), "default: { dialect: sqlite, file: data/app.db }\n");
        }
        public void Scenarios(string text, string name = "catalogue.scenarios.yaml") =>
            File.WriteAllText(Path.Combine(Root, "features", "catalogue", name), text);
        public void Dispose() => Directory.Delete(Root, true);
    }

    [Fact]
    public void Exact_scenario_filename_is_recognised_without_a_stray_warning()
    {
        using var folder = new ModelFolder();
        folder.Scenarios("scenarios: []\n");
        Assert.Empty(ModelLoader.Load(folder.Root).Diagnostics);
    }

    [Fact]
    public void Loaded_feature_exposes_a_separate_parsed_suite()
    {
        using var folder = new ModelFolder();
        folder.Scenarios("scenarios: []\n");
        var feature = Assert.Single(ModelLoader.Load(folder.Root).Features);
        Assert.Empty(Assert.IsType<ScenarioSuite>(feature.ScenarioSuite).Cases);
    }

    [Fact]
    public void No_file_is_compatible_and_wrong_names_and_unlisted_folders_are_ignored()
    {
        using var folder = new ModelFolder();
        var before = ModelLoader.Load(folder.Root);
        Assert.Empty(before.Diagnostics);
        Assert.Null(Assert.Single(before.Features).Scenarios);
        Assert.Null(before.Features[0].ScenarioSuite);
        folder.Scenarios("not: [valid", "orders.scenarios.yaml");
        var wrongName = ModelLoader.Load(folder.Root);
        Assert.Equal(Codes.StrayFile, Assert.Single(wrongName.Diagnostics).Code);
        Assert.Null(wrongName.Features[0].ScenarioSuite);
        Directory.CreateDirectory(Path.Combine(folder.Root, "features", "other"));
        File.WriteAllText(Path.Combine(folder.Root, "features", "other", "other.scenarios.yaml"), "not: [valid");
        var unlisted = ModelLoader.Load(folder.Root);
        Assert.Equal(2, unlisted.Diagnostics.Count);
        Assert.Contains(unlisted.Diagnostics, d => d.Code == Codes.UnlistedFeature);
        Assert.False(unlisted.HasErrors);
    }

    [Theory]
    [InlineData("schemaVersion: 99")]
    [InlineData("schemaVersion: '1'")]
    [InlineData("name: MissingVersion")]
    public void Schema_version_failure_returns_one_error_before_scenario_io(string version)
    {
        using var folder = new ModelFolder();
        File.WriteAllText(Path.Combine(folder.Root, "app.yaml"), version + "\nfeatures: [catalogue]\n");
        // A directory, not a readable file: loading scenarios prematurely would fail rather than merely diagnose YAML.
        Directory.CreateDirectory(Path.Combine(folder.Root, "features", "catalogue", "catalogue.scenarios.yaml"));
        var model = ModelLoader.Load(folder.Root);
        Assert.Equal(Codes.SchemaVersion, Assert.Single(model.Diagnostics).Code);
        Assert.Empty(model.Features);
    }

    [Theory]
    [MemberData(nameof(ScenarioSchemaTests.Actions), MemberType = typeof(ScenarioSchemaTests))]
    public void Parser_keeps_each_action_and_normalises_single_and_list_steps(string action)
    {
        ScenarioCase Parse(string step)
        {
            var diagnostics = new List<Diagnostic>();
            var file = YamlTreeLoader.LoadText(ScenarioSchemaTests.Case(step), "case.yaml", diagnostics);
            var suite = ScenarioParser.Parse(file, diagnostics);
            Assert.Empty(diagnostics);
            return Assert.Single(suite!.Cases);
        }
        var single = Parse(action);
        var listed = Parse("[" + action + "]");
        var a = Assert.Single(single.Steps);
        var b = Assert.Single(listed.Steps);
        Assert.Equal(a.Action, b.Action);
        Assert.Equal(a.Selector?.Text, b.Selector?.Text);
        Assert.Equal(a.Entity?.Text, b.Entity?.Text);
        Assert.Equal(a.Command?.Text, b.Command?.Text);
        Assert.Equal(a.Identity.User?.Text, b.Identity.User?.Text);
        Assert.Equal(a.Identity.Role?.Text, b.Identity.Role?.Text);
        Assert.Equal(a.Comment, b.Comment);
        Assert.Equal(a.ApprovalStep?.Text, b.ApprovalStep?.Text);
        Assert.Equal(a.Values.Entries.Select(e => e.Key.Value), b.Values.Entries.Select(e => e.Key.Value));
        if (a.Action is ScenarioAction.Approve or ScenarioAction.Reject)
            Assert.Equal(action.Contains("comment: Ready", StringComparison.Ordinal) ? "Ready" : "", a.Comment);
    }

    [Fact]
    public void Source_order_positions_and_yaml_scalar_identity_survive_parsing()
    {
        var diagnostics = new List<Diagnostic>();
        var file = YamlTreeLoader.LoadText("""
            scenarios:
              - name: First
                now: '2026-01-01T09:00:00+02:00'
                given:
                  Product:
                    - sku: on
                      label: yes
                      amount: '123456789.123456789'
                      date: 2026-01-01
                      quantity: 42
                      number: 1.2500
                      flag: true
                      optional: null
                      billing: { line1: Road }
                      children: [{ label: Home }, { label: Work }]
                when:
                  - command: RepriceProduct
                    on: on
                    as: { role: Manager }
                  - approve: { record: on, step: ManagerReview }
                    as: { user: manager.dev }
                expect: { Product: [{ sku: on }] }
              - name: Second
                given: {}
                when: { delete: on, entity: Product, as: { user: manager.dev } }
                expect: { Product: [] }
            """, "features/catalogue/catalogue.scenarios.yaml", diagnostics);
        var suite = Assert.IsType<ScenarioSuite>(ScenarioParser.Parse(file, diagnostics));
        Assert.Empty(diagnostics);
        Assert.Equal(["First", "Second"], suite.Cases.Select(c => c.Name));
        var first = suite.Cases[0];
        Assert.Equal("2026-01-01T09:00:00+02:00", first.Now!.Text);
        var rows = Assert.IsType<ScenarioList>(first.Given["Product"]);
        var row = Assert.IsType<ScenarioMap>(Assert.Single(rows.Items));
        Assert.Equal(["sku", "label", "amount", "date", "quantity", "number", "flag", "optional", "billing", "children"],
            row.Entries.Select(e => e.Key.Value));
        void Scalar(string key, ScenarioScalarKind kind, string text)
        {
            var value = Assert.IsType<ScenarioScalar>(row[key]);
            Assert.Equal(kind, value.Kind);
            Assert.Equal(text, value.Text);
        }
        Scalar("sku", ScenarioScalarKind.String, "on");
        Scalar("label", ScenarioScalarKind.String, "yes");
        Scalar("amount", ScenarioScalarKind.String, "123456789.123456789");
        Scalar("date", ScenarioScalarKind.String, "2026-01-01");
        Scalar("quantity", ScenarioScalarKind.Integer, "42");
        Scalar("number", ScenarioScalarKind.Number, "1.2500");
        Scalar("flag", ScenarioScalarKind.Boolean, "true");
        Scalar("optional", ScenarioScalarKind.Null, "null");
        Assert.Equal("Road", Assert.IsType<ScenarioScalar>(Assert.IsType<ScenarioMap>(row["billing"])["line1"]).Text);
        Assert.Equal(2, Assert.IsType<ScenarioList>(row["children"]).Items.Count);
        var selector = first.Steps[0].Selector!;
        Assert.Equal((18, 13), (selector.Source.Line, selector.Source.Col));
        Assert.Equal((6, 11), (row.Entries[0].Key.Line, row.Entries[0].Key.Col));
        Assert.Same(((YMap)((YSeq)((YMap)file.Root!)["scenarios"]!).Items[0])["given"], first.Given.Source);
        Assert.Empty(first.Steps[0].Values.Entries);
        // Content collections are snapshots, not aliases of the mutable diagnostic source tree.
        row.Node.Entries.Clear();
        Assert.Equal(10, row.Entries.Count);
        Assert.Throws<NotSupportedException>(() => ((IList<ScenarioCase>)suite.Cases).Clear());
        Assert.Throws<NotSupportedException>(() => ((IList<ScenarioStep>)first.Steps).Clear());
    }

    [Theory]
    [InlineData("scenarios: [", Codes.YamlSyntax)]
    [InlineData("scenarios: []\n---\nscenarios: []", Codes.MultipleDocuments)]
    [InlineData("scenarios: []\nscenarios: []", Codes.DuplicateKey)]
    [InlineData("scenarios: &cases []", Codes.AnchorOrMerge)]
    [InlineData("scenarios: *cases", Codes.AnchorOrMerge)]
    [InlineData("scenarios: []\n<<: { other: x }", Codes.AnchorOrMerge)]
    [InlineData("scenarios: [{}]", Codes.MissingRequired)]
    public void Malformed_or_unsafe_documents_report_locations_without_a_partial_suite(string yaml, string code)
    {
        using var folder = new ModelFolder();
        folder.Scenarios(yaml);
        var model = ModelLoader.Load(folder.Root);
        Assert.Contains(model.Diagnostics, d => d.Code == code);
        Assert.All(model.Diagnostics, d =>
        {
            Assert.Equal("features/catalogue/catalogue.scenarios.yaml", d.File);
            Assert.True(d.Line > 0 && d.Col > 0);
        });
        Assert.Null(Assert.Single(model.Features).ScenarioSuite);
    }

    [Fact]
    public void Structural_diagnostic_points_to_the_unknown_action_key()
    {
        using var folder = new ModelFolder();
        folder.Scenarios("""
            scenarios:
              - name: Example
                given: {}
                when:
                  command: RepriceProduct
                  on: TV-1
                  as: { user: manager.dev }
                  results: []
                expect: { Product: [{ sku: TV-1 }] }
            """);
        var diagnostic = Assert.Single(ModelLoader.Load(folder.Root).Diagnostics);
        Assert.Equal((Codes.UnknownKey, 8, 7), (diagnostic.Code, diagnostic.Line, diagnostic.Col));
    }

    [Fact]
    public void Scenario_content_does_not_enter_application_ui_or_infrastructure_models()
    {
        using var folder = new ModelFolder();
        File.AppendAllText(Path.Combine(folder.Root, "app.yaml"), "roles: [Manager]\n");
        File.WriteAllText(Path.Combine(folder.Root, "infra", "identity.yaml"), "devIdentity:\n  users:\n    - { name: manager.dev, roles: [Manager] }\n");
        var before = MetamodelBuilder.Build(folder.Root);
        Assert.False(before.HasErrors);
        folder.Scenarios(ScenarioSchemaTests.Case("{ delete: TV-1, entity: Product, as: { user: manager.dev } }"));
        var loaded = ModelLoader.Load(folder.Root);
        Assert.Single(loaded.Features[0].ScenarioSuite!.Cases);
        var after = MetamodelBuilder.Build(loaded);
        Assert.False(after.HasErrors);
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(before), System.Text.Json.JsonSerializer.Serialize(after));
    }

    [Fact]
    public void Scalar_kind_is_yaml_kind_even_when_a_number_exceeds_json_integer_range()
    {
        var diagnostics = new List<Diagnostic>();
        var file = YamlTreeLoader.LoadText(ScenarioSchemaTests.Case(
            "{ create: { entity: Product, set: { quantity: 9223372036854775808 } }, as: { role: Manager } }"), "case.yaml", diagnostics);
        var suite = ScenarioParser.Parse(file, diagnostics);
        Assert.Empty(diagnostics);
        var scalar = Assert.IsType<ScenarioScalar>(Assert.Single(suite!.Cases).Steps[0].Values["quantity"]);
        Assert.Equal(ScenarioScalarKind.Integer, scalar.Kind);
        Assert.Equal("9223372036854775808", scalar.Text);
    }

    [Theory]
    [InlineData("{ command: RepriceProduct, on: TV-1, input: { percent: '10.00' }, as: { role: Manager } }",
        ScenarioAction.Command, null, "RepriceProduct", "TV-1", null, "Manager", null, "", "percent", "10.00")]
    [InlineData("{ create: { entity: Product, set: { sku: TV-1 } }, as: { user: manager.dev } }",
        ScenarioAction.Create, "Product", null, null, "manager.dev", null, null, "", "sku", "TV-1")]
    [InlineData("{ update: C-1, entity: Customers.Customer, set: { name: Ada }, as: { role: Support } }",
        ScenarioAction.Update, "Customers.Customer", null, "C-1", null, "Support", null, "", "name", "Ada")]
    [InlineData("{ delete: TV-1, entity: Product, as: { user: admin.dev } }",
        ScenarioAction.Delete, "Product", null, "TV-1", "admin.dev", null, null, "", null, null)]
    [InlineData("{ approve: { record: TV-1, step: ManagerReview, comment: Ready }, as: { user: manager.dev } }",
        ScenarioAction.Approve, null, null, "TV-1", "manager.dev", null, "ManagerReview", "Ready", null, null)]
    [InlineData("{ reject: { record: TV-1, step: FinanceReview }, as: { user: finance.dev } }",
        ScenarioAction.Reject, null, null, "TV-1", "finance.dev", null, "FinanceReview", "", null, null)]
    public void Parsed_actions_match_independently_specified_payloads(string yaml, ScenarioAction action,
        string? entity, string? command, string? selector, string? user, string? role, string? approvalStep,
        string comment, string? field, string? value)
    {
        var diagnostics = new List<Diagnostic>();
        var file = YamlTreeLoader.LoadText(ScenarioSchemaTests.Case(yaml), "case.yaml", diagnostics);
        var suite = ScenarioParser.Parse(file, diagnostics);
        Assert.Empty(diagnostics);
        var step = Assert.Single(Assert.Single(suite!.Cases).Steps);
        Assert.Equal(action, step.Action);
        Assert.Equal(entity, step.Entity?.Text);
        Assert.Equal(command, step.Command?.Text);
        Assert.Equal(selector, step.Selector?.Text);
        Assert.Equal(user, step.Identity.User?.Text);
        Assert.Equal(role, step.Identity.Role?.Text);
        Assert.Equal(approvalStep, step.ApprovalStep?.Text);
        Assert.Equal(comment, step.Comment);
        if (field == null) Assert.Empty(step.Values.Entries);
        else
        {
            Assert.Equal(field, Assert.Single(step.Values.Entries).Key.Value);
            var scalar = Assert.IsType<ScenarioScalar>(step.Values[field]);
            Assert.Equal(value, scalar.Text);
            Assert.Equal(ScenarioScalarKind.String, scalar.Kind);
        }
    }
}
