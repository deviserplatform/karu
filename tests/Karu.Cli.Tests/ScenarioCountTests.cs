namespace Karu.Cli.Tests;

/// <summary>add-idempotent-commands group 4 (scenario-tests "Count expectation", design D7): <c>count</c> checks the
/// number of live records of each entity after the steps.</summary>
[Collection(CliCollection.Name)]
public class ScenarioCountTests
{
    const string TwoBrands = """
        - { create: { entity: Brand, set: { name: First } }, as: { role: Manager } }
        - { create: { entity: Brand, set: { name: Second } }, as: { role: Manager } }
        """;

    static (int Exit, string Out, string Err) Run(params string[] args)
    {
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        var exit = Program.Run(args, stdout, stderr);
        return (exit, stdout.ToString(), stderr.ToString());
    }

    [Fact]
    public void A_matching_count_passes()
    {
        using var fixture = StepFixture.Create("{}", TwoBrands, "{ count: { Brand: 2, Product: 0 } }");
        var result = Run("test", fixture.Root);
        Assert.True(result.Exit == 0, result.Out + result.Err);
        Assert.Contains("1 passed", result.Out);
    }

    [Fact]
    public void A_wrong_count_fails_with_expected_and_actual()
    {
        using var fixture = StepFixture.Create("{}", TwoBrands, "{ count: { Brand: 1 } }");
        var result = Run("test", fixture.Root);
        Assert.Equal(1, result.Exit);
        Assert.Contains("1 live Catalogue.Brand", result.Out);
        Assert.Contains("Found 2 live Catalogue.Brand.", result.Out);
    }

    [Fact]
    public void An_unknown_entity_is_a_scenario_rule_error()
    {
        using var fixture = StepFixture.Create("{}", TwoBrands, "{ count: { Brnd: 2 } }");
        var result = Run("test", fixture.Root);
        Assert.Equal(1, result.Exit);
        Assert.Contains("error KARU328: scenario 'Engine actions': entity 'Brnd' was not found in Catalogue; did you mean 'Brand'?", result.Err);
    }
}
