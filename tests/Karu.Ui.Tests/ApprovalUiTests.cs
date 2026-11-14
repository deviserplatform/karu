using System.Text.Json.Nodes;
using Karu.Metamodel;
using Karu.Metamodel.Ui;
using Karu.Ui;

namespace Karu.Ui.Tests;

public sealed class ApprovalUiTests
{
    private static ApprovalDef Definition(string name = "ProductApproval", string step = "ManagerReview", bool resolver = false) =>
        new(name, "catalogue", "Catalogue.Product", "status", "Draft",
            [new ApprovalStepDef(step, ApprovalRuleDef.Any,
                new ApprovalApproverDef(resolver ? ApprovalApproverKind.Resolver : ApprovalApproverKind.Role, resolver ? "AccountManagerOf" : "Manager"))],
            new ApprovalCompletionDef("PublishProduct", []), new ApprovalCompletionDef("RejectProduct", []));

    private static AppModel Model(params ApprovalDef[] definitions)
    {
        var original = Pilot.Model();
        var feature = original.Features.Single() with { Approvals = definitions };
        return original with { Features = [feature] };
    }

    private static UiMetadata Compute(AppModel model, Caller? caller = null, UiOverrides? ui = null) =>
        caller is null ? EffectiveUi.Compute(model, ui ?? Pilot.Ui()) : EffectiveUi.Compute(model, ui ?? Pilot.Ui(), caller);

    [Fact]
    public void Manager_metadata_has_platform_page_group_and_detail_approvals_last()
    {
        var m = Compute(Model(Definition()), new Caller("manager.dev", new HashSet<string> { "Manager", "Sales" }));
        var page = m.Pages[^1];
        Assert.Equal(("karu.MyApprovals", "approvals", "approvals", (string?)null), (page.Name, page.Template, page.Route, page.Entity));
        Assert.Equal("catalogue/product", m.StartRoute);
        Assert.Equal("Approvals", m.Navigation[^1].Label.Text);
        Assert.Equal("karu.navigation.approvals", m.Navigation[^1].Label.Key);
        Assert.Equal("My approvals", Assert.Single(m.Navigation[^1].Items).Label.Text);

        var json = JsonNode.Parse(m.ToJson())!;
        Assert.False(json["pages"]!.AsArray()[^1]!.AsObject().ContainsKey("entity"));
        var approvals = page.Approvals!;
        Assert.Equal("/api/approvals/pending", approvals.DataEndpoint);
        Assert.Equal(("karu.pages.MyApprovals", "My approvals"), (approvals.Title.Key, approvals.Title.Text));
        Assert.Equal(["record", "definition", "stepName", "requestedAt"], approvals.Columns.Select(c => c.Field));
        Assert.Equal(["Record", "Approval", "Step", "Requested"], approvals.Columns.Select(c => c.Label.Text));
        var product = Pilot.Page(m, "ProductDetail").Approvals!;
        Assert.Equal("/api/approvals/record/catalogue/Product", product.DataEndpoint);
        Assert.Equal(["approver", "status", "comment", "decidedAt"], product.Columns.Select(c => c.Field));
    }

    [Fact]
    public void Product_approval_labels_decisions_and_status_order_match_contract()
    {
        var m = Compute(Model(Definition()), new Caller("manager.dev", new HashSet<string> { "Manager" }));
        var block = Pilot.Page(m, "ProductDetail").Approvals!;
        var definition = Assert.Single(block.Definitions);
        Assert.Equal(("Catalogue.ProductApproval", "catalogue.approvals.ProductApproval", "Product approval", "Catalogue.Product", "ProductDetail"),
            (definition.Name, definition.Label.Key, definition.Label.Text, definition.Entity, definition.DetailPage));
        var step = Assert.Single(definition.Steps);
        Assert.Equal(("ManagerReview", "catalogue.approvals.ProductApproval.steps.ManagerReview", "Manager review"),
            (step.Name, step.Label.Key, step.Label.Text));
        Assert.Equal(["Approved", "Rejected"], block.Decisions.Select(d => d.Name));
        Assert.Equal(["primary", "danger"], block.Decisions.Select(d => d.Intent));
        foreach (var (decision, text) in block.Decisions.Zip(new[] { "Approve", "Reject" }))
        {
            Assert.Equal(text, decision.Label.Text);
            var input = Assert.Single(decision.Input!);
            Assert.Equal(("comment", "string", (int?)2000, (bool?)null), (input.Field, input.Type, input.MaxLength, input.Required));
        }
        Assert.Equal(["Pending", "Waiting", "Active", "Approved", "Rejected", "Skipped", "Cancelled"], block.Statuses.Select(s => s.Value));
        Assert.Equal(block.Statuses, block.Columns.Single(c => c.Field == "status").Values);
        Assert.Null(Pilot.Page(m, "BrandDetail").Approvals);
    }

    [Fact]
    public void Escalation_role_sees_my_approvals()
    {
        var plain = Definition();
        var step = plain.Steps.Single() with { Escalate = new ApprovalEscalationDef(TimeSpan.FromDays(2), "P2D", "Admin") };
        var escalating = plain with { Steps = [step] };
        var owner = new Caller("owner.dev", new HashSet<string> { "Admin" });
        Assert.Contains(Compute(Model(escalating), owner).Pages, p => p.Name == "karu.MyApprovals");
        Assert.Contains(Compute(Model(escalating), owner).Navigation, g => g.Label.Text == "Approvals");
        Assert.DoesNotContain(Compute(Model(plain), owner).Pages, p => p.Name == "karu.MyApprovals");
        var warehouse = new Caller("warehouse.dev", new HashSet<string> { "Warehouse" });
        Assert.DoesNotContain(Compute(Model(escalating), warehouse).Pages, p => p.Name == "karu.MyApprovals");
    }

    [Fact]
    public void Visibility_resolver_unrestricted_no_approval_and_feature_output()
    {
        var approvalModel = Model(Definition());
        var warehouse = Compute(approvalModel, new Caller("warehouse.dev", new HashSet<string> { "Warehouse" }));
        Assert.DoesNotContain(warehouse.Pages, p => p.Name == "karu.MyApprovals");
        Assert.DoesNotContain(warehouse.Navigation, g => g.Label.Text == "Approvals");
        Assert.NotNull(Pilot.Page(warehouse, "ProductDetail").Approvals);

        var resolver = Compute(Model(Definition(resolver: true)), new Caller("sales.dev", new HashSet<string> { "Sales" }));
        Assert.Contains(resolver.Pages, p => p.Name == "karu.MyApprovals");
        var none = Compute(Model());
        Assert.DoesNotContain(none.Pages, p => p.Name == "karu.MyApprovals");
        Assert.DoesNotContain(none.Navigation, g => g.Label.Text == "Approvals");

        var unrestricted = Compute(approvalModel);
        Assert.Contains(unrestricted.Pages, p => p.Name == "karu.MyApprovals");
        var feature = EffectiveUi.ComputeFeature(approvalModel, Pilot.Ui(), "catalogue");
        Assert.DoesNotContain(feature.Pages, p => p.Name == "karu.MyApprovals");
        Assert.Null(feature.Navigation.SingleOrDefault(g => g.Label.Text == "Approvals"));
        Assert.NotNull(Pilot.Page(feature, "ProductDetail").Approvals);
    }

    [Fact]
    public void Definitions_keep_declaration_order_and_platform_page_is_appended_after_feature_pages()
    {
        var m = Compute(Model(Definition("FirstApproval"), Definition("SecondApproval", "SecondReview")),
            new Caller("manager.dev", new HashSet<string> { "Manager" }));
        Assert.Equal("karu.MyApprovals", m.Pages[^1].Name);
        Assert.Equal(["Catalogue.FirstApproval", "Catalogue.SecondApproval"], Pilot.Page(m, "ProductDetail").Approvals!.Definitions.Select(d => d.Name));
        Assert.Equal(["Catalogue.FirstApproval", "Catalogue.SecondApproval"], m.Pages[^1].Approvals!.Definitions.Select(d => d.Name));
    }

    [Fact]
    public void Definition_has_no_detail_page_without_read_permission()
    {
        // ui-metadata "Approvals block content" / design D2: detailPage only when the caller may read the entity. A
        // resolver step shows My approvals to a caller without roles, who reads no product (design D3 start route).
        var m = Compute(Model(Definition(resolver: true)), Pilot.Caller());
        var page = Assert.Single(m.Pages);
        Assert.Equal("karu.MyApprovals", page.Name);
        Assert.Equal("approvals", m.StartRoute);
        var definition = Assert.Single(page.Approvals!.Definitions);
        Assert.Null(definition.DetailPage);
        Assert.False(JsonNode.Parse(m.ToJson())!["pages"]![0]!["approvals"]!["definitions"]![0]!.AsObject().ContainsKey("detailPage"));
    }

    [Fact]
    public void Declared_detail_override_keeps_approvals_block()
    {
        var m = Compute(Model(Definition()), new Caller("manager.dev", new HashSet<string> { "Manager" }),
            new UiOverrides([new FeatureUi("catalogue", [Pilot.ProductList(), Pilot.ProductDetail()], null)]));
        Assert.NotNull(Pilot.Page(m, "ProductDetail").Approvals);
    }
}
