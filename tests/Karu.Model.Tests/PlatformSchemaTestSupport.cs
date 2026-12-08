using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>Storage fixtures declare a postgresql data source next to mapped entities without platformSchema, so each of
/// them also carries the KARU726 warning (add-platform-schema group 1). Tests that pin one error set it aside here; the
/// fixture's expected.txt and <see cref="DatasourcePlatformSchemaTests"/> pin the warning itself.</summary>
static class PlatformSchemaTestSupport
{
    public static List<Diagnostic> WithoutPlatformSchemaWarning(this IEnumerable<Diagnostic> diagnostics) =>
        diagnostics.Where(d => d.Code != Codes.PlatformSchemaMissing).ToList();

    /// <summary>The diagnostics are exactly the one KARU726 warning at the data source.</summary>
    public static void AssertOnlyPlatformSchemaWarning(IEnumerable<Diagnostic> diagnostics)
    {
        var d = Assert.Single(diagnostics);
        Assert.Equal((Codes.PlatformSchemaMissing, Severity.Warning, "infra/datasources.yaml"), (d.Code, d.Severity, d.File));
    }
}
