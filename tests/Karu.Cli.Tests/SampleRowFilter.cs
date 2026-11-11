using Xunit;

namespace Karu.Cli.Tests;

/// <summary>Takes the row filter that add-conditions-audit-row-filter added out of a sample catalogue copy, so a test
/// that rewinds the copy to an earlier migration works on text it knows.</summary>
internal static class SampleRowFilter
{
    const string Keyword = "    rowFilter: ProductsForRole\n";
    const string Contract = "  ProductsForRole:      { kind: rowFilter, entity: Product }\n";

    public static void Remove(string catalogue)
    {
        var yaml = File.ReadAllText(catalogue);
        Assert.Contains(Keyword, yaml);
        Assert.Contains(Contract, yaml);
        File.WriteAllText(catalogue, yaml.Replace(Keyword, "").Replace(Contract, ""));
    }
}
