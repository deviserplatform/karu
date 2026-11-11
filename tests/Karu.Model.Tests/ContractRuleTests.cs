using Karu.Metamodel;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>Loads the ext-* fixtures of add-extension-sdk group 3. Their expected.txt pins the exact set of
/// diagnostics; the tests pin code, location and message.</summary>
static class ExtFixture
{
    public const string App = "features/catalogue/catalogue.app.yaml";
    public const string Ui = "features/catalogue/catalogue.ui.yaml";

    public static string Dir(string name) => Path.Combine(TestPaths.Fixtures, name);

    public static List<Diagnostic> Load(string name) => ModelLoader.Load(Dir(name)).Diagnostics;

    /// <summary>The fixture reports exactly one diagnostic, with this location, code and message.</summary>
    public static void Single(string fixture, string file, int line, int col, string code, string message, Severity severity = Severity.Error)
    {
        var d = Assert.Single(Load(fixture));
        Is(d, file, line, col, code, message, severity);
    }

    public static void Is(Diagnostic d, string file, int line, int col, string code, string message, Severity severity = Severity.Error)
    {
        Assert.Equal((severity, file, line, col, code), (d.Severity, d.File, d.Line, d.Col, d.Code));
        Assert.Equal(message, d.Message);
    }

    public static AppModel Build(string fixture)
    {
        var build = MetamodelBuilder.Build(Dir(fixture));
        Assert.False(build.HasErrors, string.Join("\n", build.Diagnostics));
        return build.Model!;
    }
}

/// <summary>Task 3.1: contract shape, names and the unused-contract warning (design D4).</summary>
public class ContractRuleTests
{
    const string App = ExtFixture.App;

    [Theory]
    [InlineData("kind: approverResolver", "declares no input", "ManagerOf:")]
    [InlineData("kind: approverResolver, input: Product, output: bool", "no output", "output:")]
    [InlineData("kind: approverResolver, input: Product, event: Changed", "only event handlers", "event:")]
    [InlineData("kind: approverResolver, input: Orders.Order", "own feature", "Orders.Order")]
    [InlineData("kind: approverResolver, input: Prodct", "did you mean 'Product'", "Prodct")]
    public void Resolver_declarations_follow_entity_input_no_output_no_event_contract(string body, string message, string token)
    {
        using var m = new ApprovalFixture(ApprovalFixture.Valid + $"\ncontracts:\n  ManagerOf: {{ {body} }}\n");
        Assert.Contains(message, m.Error(Codes.ContractShape, token).Message);
    }

    [Fact]
    public void Unused_resolver_warns_but_is_buildable()
    {
        using var m = new ApprovalFixture(ApprovalFixture.Valid + "\ncontracts:\n  ManagerOf: { kind: approverResolver, input: Catalogue.Product }\n");
        var result = m.Build();
        var warning = Assert.Single(result.Diagnostics);
        Assert.Equal((Codes.UnusedContract, Severity.Warning), (warning.Code, warning.Severity));
        Assert.Equal(ApprovalFixture.At(m.Text(), "ManagerOf:"), (warning.Line, warning.Col));
        Assert.Equal(ContractKind.ApproverResolver, result.Model!.FindContract("Catalogue.ManagerOf")!.Kind);
    }

    [Fact]
    public void Valid_fixture_loads_with_no_diagnostics() => Assert.Empty(ExtFixture.Load("ext-valid"));

    [Fact]
    public void Calculation_without_output() =>
        ExtFixture.Single("ext-calc-without-output", App, 20, 3, Codes.ContractShape,
            "contract 'IsPremium' is a calculation and declares no output; add output: string, int, decimal, bool, date or datetime");

    [Fact]
    public void Rule_with_output() =>
        ExtFixture.Single("ext-rule-with-output", App, 21, 55, Codes.ContractShape,
            "contract 'PremiumNeedsWarranty' is a rule; a rule has no output");

    [Fact]
    public void Input_in_another_feature() =>
        ExtFixture.Single("ext-input-other-feature", App, 23, 46, Codes.ContractShape,
            "contract 'ProductIsComplete' has input 'Orders.Order'; a contract's input is an entity of its own feature 'catalogue'");

    [Fact]
    public void Misspelt_input_has_a_did_you_mean() =>
        ExtFixture.Single("ext-input-misspelt", App, 23, 46, Codes.ContractShape,
            "contract 'ProductIsComplete' has input 'Prodct', which is not an entity of feature 'catalogue'; did you mean 'Product'?");

    [Fact]
    public void Contract_named_like_an_entity() =>
        ExtFixture.Single("ext-contract-named-like-entity", App, 23, 3, Codes.DuplicateElementName,
            "'Product' is already an entity in this feature; entities, queries, commands, pages and contracts of a feature need unique names, so rename the contract");

    [Fact]
    public void Contract_name_must_be_pascal_case_and_gets_no_unused_warning_on_top() =>
        ExtFixture.Single("ext-contract-casing", App, 24, 3, Codes.NameCasing,
            "contract name 'checkLabel' must be PascalCase, e.g. CheckLabel");

    [Fact]
    public void Page_named_like_a_contract() =>
        ExtFixture.Single("ext-page-named-like-contract", ExtFixture.Ui, 2, 3, Codes.DuplicateElementName,
            "'IsPremium' is already a contract in this feature; pages, entities, queries, commands and contracts of a feature need unique names, so rename the page");

    [Fact]
    public void Declared_but_unused_is_a_warning_and_the_model_builds()
    {
        ExtFixture.Single("ext-unused-contract", App, 20, 3, Codes.UnusedContract,
            "contract 'IsPremium' is not used by any computed field, rules list, command handler or subscriber", Severity.Warning);
        Assert.NotNull(ExtFixture.Build("ext-unused-contract").FindContract("Catalogue.IsPremium"));
    }
}

/// <summary>Task 4.2, contract side: the shape of a rowFilter contract (KARU901) and the unused warning (KARU908), design D4.</summary>
public class RowFilterContractRuleTests
{
    const string App = ExtFixture.App;

    [Fact]
    public void Filter_with_an_input_is_KARU901_at_input() =>
        Diag.Exact("rf-with-input", new Want(App, 8, 56, Codes.ContractShape, "A row filter declares entity only; remove 'input'."));

    [Fact]
    public void Filter_with_output_and_event_is_KARU901_at_each_key() =>
        Diag.Exact("rf-with-output-and-event",
            new Want(App, 8, 56, Codes.ContractShape, "A row filter declares entity only; remove 'output'."),
            new Want(App, 8, 70, Codes.ContractShape, "A row filter declares entity only; remove 'event'."));

    [Fact]
    public void Filter_without_entity_is_KARU901_at_the_contract() =>
        Diag.Exact("rf-no-entity", new Want(App, 8, 3, Codes.ContractShape, "A row filter needs entity."));

    [Fact]
    public void Entity_of_another_feature_is_KARU901_at_the_entity() =>
        Diag.Exact("rf-other-feature", new Want(App, 15, 47, Codes.ContractShape, "A row filter's entity is an entity of its own feature."));

    [Fact]
    public void Unknown_entity_is_KARU901_with_did_you_mean_and_no_KARU909() =>
        Diag.Exact("rf-unknown-entity", new Want(App, 8, 47, Codes.ContractShape,
            "A row filter's entity is an entity of its own feature; 'Prodct' is not one (did you mean 'Product'?)."));

    [Fact]
    public void Unused_row_filter_warns_but_is_buildable()
    {
        Diag.Exact("rf-unused", new Want(App, 8, 3, Codes.UnusedContract, "Row filter ProductsForRole is not named by any entity's rowFilter.", Severity.Warning));
        var model = ExtFixture.Build("rf-unused");
        Assert.Null(model.FindEntity("Catalogue.Product")!.RowFilter);
        Assert.Equal(ContractKind.RowFilter, model.FindContract("Catalogue.ProductsForRole")!.Kind);
    }

    [Fact]
    public void An_entitys_rowFilter_counts_as_a_use_even_when_it_names_the_wrong_kind()
    {
        // The rule is named by the filter, so KARU908 would only repeat KARU909.
        Assert.DoesNotContain(ModelLoader.Load(ExtFixture.Dir("rf-wrong-kind")).Diagnostics, d => d.Code == Codes.UnusedContract);
    }

    [Fact]
    public void Qualified_entity_of_the_own_feature_is_valid()
    {
        var model = ExtFixture.Build("rf-valid-qualified-entity");
        Assert.Equal("Catalogue.Product", model.FindContract("Catalogue.ProductsForRole")!.FilteredEntity);
        Assert.Equal("Catalogue.ProductsForRole", model.FindEntity("Catalogue.Product")!.RowFilter);
    }
}
