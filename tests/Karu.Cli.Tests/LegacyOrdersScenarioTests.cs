using Karu.Cli;

namespace Karu.Cli.Tests;

/// <summary>add-storage-mapping "Mapped tables in the scenario database": the legacy-orders sample runs its scenarios on private
/// databases built from its mapping, with no migrations folder.</summary>
[Collection(CliCollection.Name)]
public sealed class LegacyOrdersScenarioTests
{
    static string Sample()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "samples", "legacy-orders");
    }

    static (int Exit, string Out, string Err) Run(params string[] args)
    {
        var stdout = new StringWriter(); var stderr = new StringWriter();
        return (Program.Run(args, stdout, stderr), stdout.ToString(), stderr.ToString());
    }

    [Fact]
    public void Every_legacy_orders_case_passes_on_a_private_database_without_migrations()
    {
        var sample = Sample();
        Assert.False(Directory.Exists(Path.Combine(sample, "migrations")));
        var first = Run("test", sample);
        Assert.True(first.Exit == 0, first.Out + first.Err);
        Assert.Equal("", first.Err);
        foreach (var name in new[] { "A flagged product is not listed", "A cancelled order is not found", "Deleting an order item removes it", "Creating an order with a customer" })
            Assert.Contains("PASS features/sales/sales.scenarios.yaml", first.Out.Split('\n').Single(l => l.Contains(name)));
        Assert.Contains("4 scenario(s), 4 passed, 0 failed", first.Out);
        Assert.Equal(first, Run("test", sample));
        Assert.False(Directory.Exists(Path.Combine(sample, "migrations")));
        Assert.False(Directory.Exists(Path.Combine(sample, "data")) && Directory.GetFiles(Path.Combine(sample, "data"), "scenario*").Length > 0);
    }
}
