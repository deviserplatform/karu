using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>KARU723 (add-storage-mapping group 4, design D1 item 7): writes of read-only and delete-disabled entities. Fixtures
/// storage-rule-* hold the base model with one command, handler, permission or UI page added.</summary>
public class StorageWriteRuleTests
{
    static string Fixture(string name) => Path.Combine(TestPaths.Fixtures, name);

    [Theory]
    [InlineData("storage-rule-command-on-read-only", "features/sales/sales.app.yaml", 39, 3, "'Employee' is read-only in infra/storage/sales.yaml")]
    [InlineData("storage-rule-permission-on-read-only", "features/sales/sales.app.yaml", 39, 30, "'Employee' is read-only in infra/storage/sales.yaml")]
    [InlineData("storage-rule-permission-delete-disabled", "features/sales/sales.app.yaml", 39, 15, "deletes of 'Customer' are disabled in infra/storage/sales.yaml")]
    [InlineData("storage-rule-handler-creates-read-only", "features/sales/sales.app.yaml", 36, 74, "'Employee' is read-only in infra/storage/sales.yaml")]
    [InlineData("storage-rule-delete-command-disabled", "features/sales/sales.app.yaml", 39, 3, "deletes of 'Customer' are disabled in infra/storage/sales.yaml")]
    [InlineData("storage-rule-form-page-on-read-only", "features/sales/sales.ui.yaml", 5, 15, "'Employee' is read-only in infra/storage/sales.yaml")]
    public void Fixture_reports_KARU723(string fixture, string file, int line, int col, string message)
    {
        var d = Assert.Single(ModelLoader.Load(Fixture(fixture)).Diagnostics.WithoutPlatformSchemaWarning());
        Assert.Equal((Codes.ReadOnlyWrite, Severity.Error, file, line, col, message), (d.Code, d.Severity, d.File, d.Line, d.Col, d.Message));
    }

    [Fact]
    public void Read_permission_on_a_read_only_entity_and_generate_none_are_accepted()
    {
        // The base model's Employee is read-only with generate: none and has no write entries; a read permission is fine.
        PlatformSchemaTestSupport.AssertOnlyPlatformSchemaWarning(ModelLoader.Load(Fixture("storage-rule-valid")).Diagnostics);
    }
}
