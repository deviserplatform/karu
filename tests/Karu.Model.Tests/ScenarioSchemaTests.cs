using Karu.Model.Diagnostics;
using Karu.Model.Schema;
using Karu.Model.Yaml;

namespace Karu.Model.Tests;

public class ScenarioSchemaTests
{
    const string CommandStep = "{ command: RepriceProduct, on: TV-1, input: { percent: '10.00' }, as: { role: Manager } }";
    internal static string Case(string step, string expect = "{ Product: [{ sku: TV-1 }] }", string given = "{}") =>
        $"scenarios:\n  - name: Example\n    given: {given}\n    when: {step}\n    expect: {expect}\n";

    internal static List<Diagnostic> Check(string text)
    {
        var diagnostics = new List<Diagnostic>();
        var file = YamlTreeLoader.LoadText(text, "features/catalogue/catalogue.scenarios.yaml", diagnostics);
        if (diagnostics.Count == 0) diagnostics.AddRange(new SchemaCheck().Validate(file, "scenarios"));
        return diagnostics;
    }

    [Fact]
    public void A_single_create_step_is_a_scenario_document()
    {
        Assert.Empty(Check("""
            scenarios:
              - name: Create a product
                given: {}
                when:
                  create: { entity: Product, set: {} }
                  as: { user: manager.dev }
                expect:
                  Product: [{ sku: TV-1 }]
            """));
    }

    public static TheoryData<string> Actions => new()
    {
        "{ command: RepriceProduct, on: TV-1, input: { percent: '10.00' }, as: { role: Manager } }",
        "{ command: RepriceProduct, on: TV-1, as: { role: Manager } }",
        "{ create: { entity: Product, set: {} }, as: { user: manager.dev } }",
        "{ update: C-1, entity: Customers.Customer, set: {}, as: { role: Support } }",
        "{ delete: TV-1, entity: Product, as: { user: admin.dev } }",
        "{ approve: { record: TV-1, step: ManagerReview, comment: Ready }, as: { user: manager.dev } }",
        "{ reject: { record: TV-1, step: FinanceReview }, as: { user: finance.dev } }"
    };

    [Theory]
    [MemberData(nameof(Actions))]
    public void All_six_action_forms_accept_single_and_list_steps(string action)
    {
        Assert.Empty(Check(Case(action)));
        Assert.Empty(Check(Case("[" + action + "]")));
    }

    public static TheoryData<string> InvalidSteps => new()
    {
        "[]", "{}", "null", "[{}]",
        "{ command: X, on: A }",
        "{ command: X, as: { role: Manager } }",
        "{ command: X, on: A, as: {} }",
        "{ command: X, on: A, as: { user: x, role: Manager } }",
        "{ command: X, on: A, as: { users: [x] } }",
        "{ command: X, on: A, as: { user: 1 } }",
        "{ command: X, on: A, as: { role: Manager, extra: x } }",
        "{ command: X, delete: A, on: A, entity: Product, as: { role: Manager } }",
        "{ command: X, on: A, input: [], as: { role: Manager } }",
        "{ command: X, on: A, results: [], as: { role: Manager } }",
        "{ create: { entity: Product }, as: { role: Manager } }",
        "{ create: { set: {} }, as: { role: Manager } }",
        "{ create: { entity: Product, set: {}, extra: x }, as: { role: Manager } }",
        "{ create: { entity: Product, set: {} }, set: {}, as: { role: Manager } }",
        "{ update: A, set: {}, as: { role: Manager } }",
        "{ update: A, entity: Product, as: { role: Manager } }",
        "{ update: { record: A }, entity: Product, set: {}, as: { role: Manager } }",
        "{ delete: A, as: { role: Manager } }",
        "{ delete: A, entity: Product, set: {}, as: { role: Manager } }",
        "{ approve: { step: ManagerReview }, as: { role: Manager } }",
        "{ approve: { record: A }, as: { role: Manager } }",
        "{ reject: { record: A, step: FinanceReview, comment: null }, as: { role: Finance } }",
        "{ approve: { record: A, step: X, extra: true }, as: { role: Manager } }"
    };

    [Theory]
    [MemberData(nameof(InvalidSteps))]
    public void Ambiguous_missing_and_unknown_action_keys_are_refused(string step) => Assert.NotEmpty(Check(Case(step)));

    [Theory]
    [InlineData("{}")]
    [InlineData("{ Product: [{}] }")]
    [InlineData("{ Product: {} }")]
    [InlineData("{ results: [] }")]
    [InlineData("{ live: [] }")]
    [InlineData("{ deleted: [] }")]
    [InlineData("{ rejected: false }")]
    [InlineData("{ forbidden: false }")]
    [InlineData("{ rejected: 'true' }")]
    [InlineData("{ rejected: true, errors: [] }")]
    [InlineData("{ rejected: true, errors: [{ rule: X, field: sku }] }")]
    [InlineData("{ rejected: true, errors: [{ code: notAvailable }] }")]
    [InlineData("{ rejected: true, errors: [{}] }")]
    [InlineData("{ Approval: [{ step: X, state: Requested }] }")]
    [InlineData("{ Approval: [{ record: A, state: Requested }] }")]
    [InlineData("{ Approval: [{ record: A, step: X }] }")]
    [InlineData("{ Approval: [{ record: A, step: X, state: Requested, extra: x }] }")]
    [InlineData("{ Notification: [{ message: Hello }] }")]
    [InlineData("{ Notification: [{ to: manager.dev }] }")]
    [InlineData("{ Notification: [{ to: { user: manager.dev }, message: Hello }] }")]
    public void Invalid_expectation_shapes_are_refused(string expect) =>
        Assert.NotEmpty(Check(Case(CommandStep, expect)));

    [Theory]
    [InlineData("{ rejected: true, errors: [{ rule: PremiumNeedsWarranty }, { field: billing.line1 }] }")]
    [InlineData("{ forbidden: true }")]
    [InlineData("{ Product: [] }")]
    [InlineData("{ Approval: [{ record: TV-1, step: ManagerReview, state: Requested }] }")]
    [InlineData("{ Notification: [{ to: manager.dev, message: Hello }, { to: { role: Manager }, message: Hello }] }")]
    [InlineData("{ Customers.Customer: [{ number: C-1, billing: { line1: Road }, addresses: [{ label: Work }] }] }")]
    public void Supported_partial_and_platform_expectations_are_valid(string expect) =>
        Assert.Empty(Check(Case(CommandStep, expect)));

    [Theory]
    [InlineData("name")]
    [InlineData("given")]
    [InlineData("when")]
    [InlineData("expect")]
    public void Every_case_key_is_required(string key)
    {
        var text = Case(CommandStep);
        text = string.Join('\n', text.Split('\n').Where(line => !line.TrimStart(' ', '-').StartsWith(key + ":", StringComparison.Ordinal)));
        Assert.NotEmpty(Check(text));
    }

    [Fact]
    public void Empty_suite_and_comments_are_valid_but_empty_documents_and_extra_case_keys_are_not()
    {
        Assert.Empty(Check("# no examples yet\nscenarios: []\n"));
        Assert.NotEmpty(Check("{}"));
        Assert.NotEmpty(Check(Case(CommandStep) + "    results: []\n"));
        Assert.NotEmpty(Check(Case(CommandStep).Replace("name: Example", "name: ''")));
        Assert.NotEmpty(Check(Case(CommandStep, given: "{ Product: [{}] }")));
    }

    [Fact]
    public void Every_documented_yaml_example_uses_the_shared_schema()
    {
        var path = Path.Combine(TestPaths.Schemas, "..", "docs", "design", "scenario-test-format.md");
        var examples = System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(path), @"```yaml\r?\n([\s\S]*?)```");
        Assert.Equal(5, examples.Count);
        foreach (System.Text.RegularExpressions.Match example in examples)
            Assert.Empty(Check(example.Groups[1].Value));
    }

    [Theory]
    [InlineData(SchemaCheck.Manifest)]
    [InlineData(SchemaCheck.App)]
    [InlineData(SchemaCheck.Ui)]
    [InlineData(SchemaCheck.Datasources)]
    [InlineData(SchemaCheck.Identity)]
    [InlineData(SchemaCheck.Notifications)]
    [InlineData(SchemaCheck.Connectors)]
    [InlineData(SchemaCheck.Jobs)]
    public void Scenario_keyword_is_not_legal_in_any_production_schema(string schema)
    {
        var file = YamlTreeLoader.LoadText("scenarios: []\n", "production.yaml", new());
        // Datasource keys are user-chosen source names, so its refusal is a type error rather than an unknown key.
        var code = schema == SchemaCheck.Datasources ? Codes.WrongType : Codes.UnknownKey;
        Assert.Contains(new SchemaCheck().Validate(file, schema), d => d.Code == code && d.Message.Contains("scenarios", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("{ command: RepriceProduct, on: TV-1, input: [], as: { role: Manager } }", "/scenarios/0/when/input")]
    [InlineData("{ create: TV-1, as: { role: Manager } }", "/scenarios/0/when/create")]
    [InlineData("{ approve: TV-1, as: { role: Manager } }", "/scenarios/0/when/approve")]
    [InlineData("{ reject: TV-1, as: { role: Manager } }", "/scenarios/0/when/reject")]
    public void Nested_type_errors_keep_the_actual_action_and_offending_node(string step, string pointer)
    {
        var text = Case(step);
        var file = YamlTreeLoader.LoadText(text, "features/catalogue/catalogue.scenarios.yaml", new());
        var node = file.PointerToNode(pointer)!;
        var diagnostic = Assert.Single(Check(text));
        Assert.Equal(Codes.WrongType, diagnostic.Code);
        Assert.Equal((node.Line, node.Col), (diagnostic.Line, diagnostic.Col));
        Assert.Contains("must be a block of keys", diagnostic.Message);
        Assert.Contains(pointer.Split('/')[^1], diagnostic.Message);
    }
}
