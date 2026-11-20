using Karu.Metamodel;
using Karu.Model;
using Karu.Ui;

namespace Karu.Ui.Tests;

public sealed class SampleScenarioApprovalUiTests
{
    static string Sample()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Karu.slnx"))) root = root.Parent;
        return Path.Combine(root!.FullName, "samples/backoffice");
    }

    [Theory]
    [InlineData("Manager", true)]
    [InlineData("Finance", true)]
    [InlineData("Warehouse", false)]
    public void Actual_sample_exposes_ordered_reviews_to_product_readers_and_my_approvals_only_to_eligible_roles(string role, bool eligible)
    {
        var build = MetamodelBuilder.Build(Sample());
        Assert.Empty(build.Diagnostics);
        var ui = EffectiveUi.Compute(build.Model!, build.Ui, new Caller(null, new HashSet<string> { role }));
        Assert.Equal(eligible, ui.Pages.Any(p => p.Name == "karu.MyApprovals"));
        Assert.Equal(eligible, ui.Navigation.Any(g => g.Label.Text == "Approvals"));
        var detail = ui.Pages.Single(p => p.Name == "ProductDetail");
        var definition = Assert.Single(detail.Approvals!.Definitions);
        Assert.Equal("Catalogue.ProductApproval", definition.Name);
        Assert.Equal(new[] { "ManagerReview", "FinanceReview" }, definition.Steps.Select(s => s.Name));
        Assert.Equal(new[] { "Manager review", "Finance review" }, definition.Steps.Select(s => s.Label.Text));
        Assert.Equal(new[] { "catalogue.approvals.ProductApproval.steps.ManagerReview", "catalogue.approvals.ProductApproval.steps.FinanceReview" }, definition.Steps.Select(s => s.Label.Key));
        Assert.Equal(new[] { "Approved", "Rejected" }, detail.Approvals.Decisions.Select(d => d.Name));
        if (role == "Finance")
        {
            var product = build.Model!.FindEntity("Catalogue.Product")!;
            Assert.Contains("Finance", product.Permissions.Read);
            Assert.DoesNotContain("Finance", product.Permissions.Create);
            Assert.DoesNotContain("Finance", product.Permissions.Update);
            Assert.DoesNotContain("Finance", product.Permissions.Delete);
        }
    }
}
