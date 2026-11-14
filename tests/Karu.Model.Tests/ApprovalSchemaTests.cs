using Karu.Metamodel;
using Karu.Model.Diagnostics;
using Karu.Model.Schema;
using Karu.Model.Yaml;

namespace Karu.Model.Tests;

public class ApprovalSchemaTests
{
    const string Approval = """
        approvals:
          ProductApproval:
            on: Product
            renamedFrom: ItemApproval
            trigger: { enters: Draft }
            steps:
              - name: Review
                approvers: { role: Manager }
                rule: any
              - name: Finance
                approvers: { resolver: ManagerOf }
                rule: { atLeast: 2 }
                when: { field: price, op: ge, value: 5000.00 }
            onApproved: PublishProduct
            onRejected: { command: RejectProduct, input: { reason: $comment } }
        """;

    static IReadOnlyList<Diagnostic> Check(string yaml)
    {
        var diagnostics = new List<Diagnostic>();
        var file = YamlTreeLoader.LoadText(yaml, "approval.app.yaml", diagnostics);
        diagnostics.AddRange(new SchemaCheck().Validate(file, SchemaCheck.App));
        return diagnostics;
    }

    [Fact]
    public void Approval_declaration_accepts_role_resolver_threshold_condition_and_comment_binding() => Assert.Empty(Check(Approval));

    [Theory]
    [InlineData("{ role: Manager }", "{}")]
    [InlineData("{ role: Manager }", "{ role: Manager, resolver: ManagerOf }")]
    [InlineData("{ role: Manager }", "{ role: Manager, extra: true }")]
    [InlineData("rule: any", "rule: unanimous")]
    [InlineData("rule: any", "rule: { atLeast: 0 }")]
    [InlineData("rule: any", "rule: { atLeast: -1 }")]
    [InlineData("rule: any", "rule: { atLeast: 1.5 }")]
    [InlineData("rule: any", "rule: { atLeast: 2, extra: true }")]
    [InlineData("reason: $comment", "reason: $input.reason")]
    [InlineData("command: RejectProduct", "unknown: RejectProduct")]
    [InlineData("trigger: { enters: Draft }", "trigger: { enters: Draft, field: status }")]
    [InlineData("rule: any", "rule: any\n        delegate: { to: { role: Admin } }")]
    [InlineData("rule: any", "rule: any\n        delegation: true")]
    [InlineData("rule: any", "rule: any\n        reassignment: true")]
    public void Invalid_shapes_have_positioned_schema_errors(string from, string to)
    {
        Assert.Contains(from, Approval);
        var errors = Check(Approval.Replace(from, to));
        Assert.NotEmpty(errors);
        Assert.All(errors, d => { Assert.True(d.Line > 0); Assert.True(d.Col > 0); });
    }

    [Fact]
    public void Empty_steps_and_missing_completion_are_rejected()
    {
        Assert.NotEmpty(Check("approvals: { Review: { on: Product, trigger: { enters: Draft }, steps: [], onApproved: Publish, onRejected: Reject } }"));
        Assert.NotEmpty(Check("approvals: { Review: { on: Product, trigger: { enters: Draft }, steps: [{ name: Manager, approvers: { role: Manager }, rule: all }], onApproved: Publish } }"));
    }

    [Theory]
    [InlineData("Item")]
    [InlineData("Catalogue.Item")]
    public void Registry_hints_accept_local_and_qualified_names_without_changing_field_hints(string old) =>
        Assert.Empty(Check($"entities: {{ Product: {{ renamedFrom: {old}, fields: {{ title: {{ type: string, renamedFrom: name }} }} }} }}"));

    [Fact]
    public void Resolver_declaration_and_all_rule_are_schema_shapes() =>
        Assert.Empty(Check(Approval.Replace("rule: any", "rule: all") + "\ncontracts: { ManagerOf: { kind: approverResolver, input: Product } }\n"));

    // Semantic validation is group 3. This fixture exercises the builder in isolation, never claiming
    // that clearing diagnostics is a supported user loading path.
    [Fact]
    public void Builder_resolves_order_conditions_hints_system_permission_and_resolver_kind()
    {
        var dir = Path.Combine(Path.GetTempPath(), "karu-approval-shape-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "infra"));
            Directory.CreateDirectory(Path.Combine(dir, "features/catalogue"));
            File.WriteAllText(Path.Combine(dir, "app.yaml"), "schemaVersion: 1\nname: approval\nfeatures: [catalogue]\nroles: [Manager]\n");
            File.WriteAllText(Path.Combine(dir, "infra/datasources.yaml"), "default: { dialect: sqlite, file: data/test.db }\n");
            File.WriteAllText(Path.Combine(dir, "features/catalogue/catalogue.app.yaml"), """
                entities:
                  Product:
                    renamedFrom: Item
                    fields:
                      title: { type: string }
                      price: { type: decimal }
                      status: { type: enum, values: [Draft, Active], default: Draft }
                stateMachines:
                  Product.status: { Draft: [Active], Active: [Draft] }
                commands:
                  PublishProduct: { on: Product, transition: { from: Draft, to: Active } }
                  RejectProduct: { on: Product, sets: { title: $input.reason }, input: { reason: { type: string } } }
                permissions:
                  PublishProduct: [System]
                  RejectProduct: [System]
                contracts:
                  ManagerOf: { kind: approverResolver, input: Product }
                """ + "\n" + Approval);
            var loaded = ModelLoader.Load(dir);
            loaded.Diagnostics.Clear();
            var model = MetamodelBuilder.Build(loaded).Model!;
            var approval = Assert.Single(model.Approvals);
            Assert.Equal(("Catalogue.Product", "status", "Draft", "Catalogue.ItemApproval"),
                (approval.Entity, approval.TriggerField, approval.TriggerState, approval.RenamedFrom));
            Assert.Equal(new[] { "Review", "Finance" }, approval.Steps.Select(s => s.Name));
            Assert.Equal(ApprovalApproverKind.Role, approval.Steps[0].Approver.Kind);
            Assert.Equal("Manager", approval.Steps[0].Approver.Name);
            Assert.Equal(ContractKind.ApproverResolver, approval.Steps[1].Approver.Resolver!.Kind);
            Assert.Equal(2, approval.Steps[1].Rule.AtLeast);
            Assert.NotNull(approval.Steps[1].When);
            Assert.Equal("Catalogue.PublishProduct", approval.OnApproved.Command);
            Assert.Equal(ApprovalInputSourceKind.Comment, Assert.Single(approval.OnRejected.Inputs).Source.Kind);
            Assert.Equal("Catalogue.Item", model.FindEntity("Catalogue.Product")!.RenamedFrom);
            Assert.True(model.FindCommand("catalogue", "PublishProduct")!.SystemOnly);
            Assert.Empty(model.FindCommand("catalogue", "PublishProduct")!.Roles);
            Assert.DoesNotContain("System", model.Roles);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }
}
