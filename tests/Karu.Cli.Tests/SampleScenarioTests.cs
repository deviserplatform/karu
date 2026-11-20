using Karu.Cli;
using Karu.Model;

namespace Karu.Cli.Tests;

[Collection(CliCollection.Name)]
public sealed class SampleScenarioTests
{
    static (int Exit, string Out, string Err) Run(params string[] args)
    {
        var stdout = new StringWriter(); var stderr = new StringWriter();
        return (Program.Run(args, stdout, stderr), stdout.ToString(), stderr.ToString());
    }

    [Fact]
    public void Executable_sample_covers_business_refusals_reviews_notifications_values_and_fake_ports_repeatedly()
    {
        using var fixture = new ScenarioFixture(preserveSampleScenarios: true);
        fixture.BuildExtension("Catalogue.Extensions");
        fixture.BuildExtension("Customers.Extensions");
        var loaded = ModelLoader.Load(fixture.Root);
        Assert.Empty(loaded.Diagnostics);
        var catalogue = loaded.Features.Single(f => f.Folder == "catalogue").ScenarioSuite!.Cases;
        var customers = loaded.Features.Single(f => f.Folder == "customers").ScenarioSuite!.Cases;
        Assert.Equal(7, catalogue.Count); Assert.Equal(4, customers.Count);
        Assert.Contains(catalogue, c => c.Name == "Premium products require twelve warranty months");
        Assert.Contains(catalogue, c => c.Name == "Manager approval leaves Draft awaiting Finance");
        Assert.Contains(catalogue, c => c.Name == "Finance approval completes publication");
        Assert.Contains(catalogue, c => c.Name == "Finance rejection leaves the product Draft");
        Assert.Contains(catalogue, c => c.Name == "A new product stores its Manager notification");
        Assert.Contains(customers, c => c.Name == "Blocking a customer stores the reason and nested addresses");
        Assert.Contains(customers, c => c.Name == "The Development fake verifies a business tax number");
        Assert.Contains(customers, c => c.Name == "Business customers require a tax number");
        Assert.Contains(customers, c => c.Name == "A qualified catalogue reference resolves across feature boundaries");
        var sentinel = File.ReadAllBytes(fixture.DeploymentFile);
        foreach (var selection in new[] { "", "catalogue", "customers" })
        {
            var args = selection == "" ? new[] { "test", fixture.Root } : new[] { "test", fixture.Root, selection };
            var first = Run(args);
            Assert.True(first.Exit == 0, first.Out + first.Err);
            Assert.Equal("", first.Err);
            var cases = selection == "" ? catalogue.Concat(customers).ToArray() : selection == "catalogue" ? catalogue.ToArray() : customers.ToArray();
            Assert.Equal(cases.Length, first.Out.Split('\n').Count(l => l.StartsWith("PASS ")));
            foreach (var scenario in cases) Assert.Contains(scenario.Name, first.Out);
            Assert.Contains($"{cases.Length} scenario(s), {cases.Length} passed, 0 failed", first.Out);
            Assert.Equal(first, Run(args));
        }
        Assert.Equal(sentinel, File.ReadAllBytes(fixture.DeploymentFile));
    }
}
