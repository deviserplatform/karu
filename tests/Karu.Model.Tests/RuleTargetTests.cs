using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>Task 3.3: entity and command <c>rules</c> lists (KARU904, KARU807), and the guarantee that a model with
/// contract errors is reported with diagnostics and never reaches the builder's "Unvalidated" throws.</summary>
public class RuleTargetTests
{
    const string App = ExtFixture.App;

    [Fact]
    public void Rule_on_another_entity() =>
        ExtFixture.Single("ext-rule-other-entity", App, 16, 13, Codes.RuleTarget,
            "rule 'PremiumNeedsWarranty' has input 'Catalogue.Product', not 'Catalogue.Brand'");

    [Fact]
    public void Calculation_listed_as_a_rule() =>
        ExtFixture.Single("ext-rules-calculation", App, 11, 35, Codes.RuleTarget, "'IsPremium' is a calculation; rules names rules only");

    [Fact]
    public void Rules_on_a_delete_command() =>
        ExtFixture.Single("ext-rules-delete", App, 21, 5, Codes.RuleTarget, "delete commands take no rules yet");

    [Fact]
    public void Unknown_rule_has_a_did_you_mean() =>
        ExtFixture.Single("ext-rules-unknown", App, 17, 32, Codes.RuleTarget,
            "'PremiumNeedsWarrnty' is not a contract of feature 'catalogue'; did you mean 'PremiumNeedsWarranty'?");

    [Fact]
    public void Rule_listed_twice_also_when_qualified() =>
        ExtFixture.Single("ext-rules-twice", App, 11, 35, Codes.RuleTarget, "rule 'Catalogue.PremiumNeedsWarranty' is listed twice");

    [Fact]
    public void Rules_only_command_still_does_nothing() =>
        ExtFixture.Single("ext-rules-only", App, 18, 3, Codes.CommandShape,
            "command 'CheckProduct' does nothing: a command declares 'transition', 'sets', 'handler', 'collection' or 'kind'");

    public static TheoryData<string> Fixtures() =>
        new(Directory.GetDirectories(TestPaths.Fixtures).Select(d => Path.GetFileName(d)!).OrderBy(x => x));

    // The builder throws "Unvalidated ..." on contract input the rules should catch: every fixture must either build
    // or return its diagnostics.
    [Theory]
    [MemberData(nameof(Fixtures))]
    public void Building_any_fixture_never_throws(string fixture)
    {
        var build = MetamodelBuilder.Build(ModelLoader.Load(ExtFixture.Dir(fixture)));
        Assert.Equal(build.HasErrors, build.Model == null);
    }

    // The edits of ContractSchemaTests.Unvalidated_contract_input_throws and more, now with the loader's diagnostics.
    [Theory]
    [InlineData("IsPremium:            { kind: calculation, input: Product, output: bool }", "IsPremium: { kind: calculation, input: Product }", "KARU901")]
    [InlineData("PremiumNeedsWarranty: { kind: rule, input: Product }", "PremiumNeedsWarranty: { kind: rule, input: Product, output: bool }", "KARU901")]
    [InlineData("PremiumNeedsWarranty: { kind: rule, input: Product }", "PremiumNeedsWarranty: { kind: rule, input: Prodct }", "KARU901")]
    [InlineData("ProductIsComplete:    { kind: rule, input: Product }", "ProductIsComplete: { kind: rule, input: Product, reads: [Missing] }", "KARU905")]
    [InlineData("computed: IsPremium, stored: true", "computed: IsPremum, stored: true", "KARU902")]
    [InlineData("computed: IsPremium, stored: true", "computed: PremiumNeedsWarranty, stored: true", "KARU902")]
    [InlineData("{ type: string, computed: ProductLabel }", "{ type: bool, computed: ProductLabel }", "KARU902")]
    [InlineData("{ type: string, computed: ProductLabel }", "{ type: string, computed: ProductLabel, required: true }", "KARU903")]
    [InlineData("{ type: string, computed: ProductLabel }", "{ ref: Product, computed: ProductLabel }", "KARU903")]
    [InlineData("{ type: string, computed: ProductLabel }", "{ type: enum, values: [Short], computed: ProductLabel }", "KARU903")]
    [InlineData("decidedAt:      { type: datetime }", "decidedAt:      { type: datetime, stored: true }", "KARU903")]
    [InlineData("sets: { decidedAt: $now }", "sets: { decidedAt: $now }\n    input: { flag: { type: bool, stored: true } }", "KARU903")]
    [InlineData("rules: [PremiumNeedsWarranty]", "rules: [IsPremium]", "KARU904")]
    [InlineData("rules: [PremiumNeedsWarranty]", "rules: [PremiumNeedsWarranty, PremiumNeedsWarranty]", "KARU904")]
    [InlineData("rules: [ProductIsComplete]", "rules: [ProductIsCompleted]", "KARU904")]
    [InlineData("    sets: { decidedAt: $now }\n", "    kind: delete\n", "KARU904")]
    [InlineData("    sets: { decidedAt: $now }\n", "    sets: { premium: $now }\n", "KARU808")]
    public void Contract_errors_are_diagnostics_and_never_reach_the_builder(string from, string to, string code)
    {
        var dir = Path.Combine(Path.GetTempPath(), "karu-ext-rules-" + Guid.NewGuid().ToString("N"));
        try
        {
            foreach (var file in Directory.GetFiles(ExtFixture.Dir("ext-valid"), "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(dir, Path.GetRelativePath(ExtFixture.Dir("ext-valid"), file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }
            var app = Path.Combine(dir, App);
            var text = File.ReadAllText(app);
            Assert.Contains(from, text);
            File.WriteAllText(app, text.Replace(from, to));
            var loaded = ModelLoader.Load(dir);
            Assert.Contains(loaded.Diagnostics, d => d.Severity == Severity.Error && d.Code == code);
            var build = MetamodelBuilder.Build(loaded);
            Assert.Null(build.Model);
            Assert.NotEmpty(build.Diagnostics);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}
