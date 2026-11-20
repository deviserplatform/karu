namespace Karu.Cli.Tests;

[Collection(CliCollection.Name)]
public sealed class ScenarioRewindCompatibilityTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Rewinds_remove_case_references_and_definition_only_additions_without_changing_migrations(bool finance)
    {
        using var fixture = new ScenarioFixture();
        var path = Path.Combine(fixture.Root, "features/catalogue/catalogue.app.yaml");
        var original = File.ReadAllText(path);
        var historical = SampleApprovals.Remove(original);
        var files = Directory.GetFiles(Path.Combine(fixture.Root, "migrations"), "*", SearchOption.AllDirectories)
            .ToDictionary(f => f, File.ReadAllBytes);
        if (finance) ScenarioApprovalStepTests.TwoSteps(fixture);
        fixture.Write("features/customers/customers.scenarios.yaml", "scenarios: []\n");
        Assert.Equal(historical, SampleApprovals.Remove(File.ReadAllText(path)));
        SampleCustomers.Remove(fixture.Root);
        Assert.Empty(Directory.GetFiles(fixture.Root, "*.scenarios.yaml", SearchOption.AllDirectories));
        foreach (var (file, bytes) in files)
            if (File.Exists(file)) Assert.Equal(bytes, File.ReadAllBytes(file));
    }
}
