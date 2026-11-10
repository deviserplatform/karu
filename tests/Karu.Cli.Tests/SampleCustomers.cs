namespace Karu.Cli.Tests;

/// <summary>What add-children-and-value-objects D12 added to the sample (group 12): the <c>customers</c> feature, its
/// entry in <c>app.yaml</c> and the 0004 scripts. Tests that rewind a sample copy to an earlier migration take it out
/// first, so the copy matches the sample as it was at that migration and the goldens stay byte-identical; the
/// snapshot rewinds with the PriceChange cut (Customers entities follow it) or is deleted with the migrations folder.</summary>
internal static class SampleCustomers
{
    const string Listed = "features: [catalogue, customers]";
    const string Before = "features: [catalogue]";

    /// <summary>Removes the customers feature and its 0004 scripts from a sample copy.</summary>
    public static void Remove(string model)
    {
        var app = Path.Combine(model, "app.yaml");
        var yaml = File.ReadAllText(app);
        Assert.Contains(Listed, yaml);
        File.WriteAllText(app, yaml.Replace(Listed, Before));
        Directory.Delete(Path.Combine(model, "features", "customers"), true);
        var migrations = Path.Combine(model, "migrations");
        if (Directory.Exists(migrations))
            foreach (var f in Directory.GetFiles(migrations, "0004_*.sql", SearchOption.AllDirectories)) File.Delete(f);
    }

    /// <summary>Puts the feature back from the real sample (app.yaml and the feature folder only).</summary>
    public static void Restore(string model, string sample)
    {
        File.Copy(Path.Combine(sample, "app.yaml"), Path.Combine(model, "app.yaml"), true);
        var target = Path.Combine(model, "features", "customers");
        Directory.CreateDirectory(target);
        foreach (var f in Directory.GetFiles(Path.Combine(sample, "features", "customers")))
            File.Copy(f, Path.Combine(target, Path.GetFileName(f)), true);
    }
}
