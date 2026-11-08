namespace Karu.Metamodel.Tests;

public class ApprovalMetamodelTests
{
    static ApprovalCompletionDef Completion() => new("Catalogue.Finish", []);
    static ApprovalStepDef Step(string name) => new(name, ApprovalRuleDef.Any, new(ApprovalApproverKind.Role, "Manager"));

    [Fact]
    public void Approval_collections_are_ordered_defensive_and_read_only_even_after_with()
    {
        var steps = new List<ApprovalStepDef> { Step("First"), Step("Second") };
        var approval = new ApprovalDef("Review", "catalogue", "Catalogue.Product", "status", "Draft", steps, Completion(), Completion());
        var changed = approval with { Steps = steps };
        var feature = new FeatureDef("catalogue", "Catalogue", []) { Approvals = new List<ApprovalDef> { approval } };
        var replaced = feature with { Approvals = new List<ApprovalDef> { changed } };
        steps.Clear();
        Assert.Equal(new[] { "First", "Second" }, approval.Steps.Select(s => s.Name));
        Assert.Equal(2, changed.Steps.Count);
        Assert.Throws<NotSupportedException>(() => ((IList<ApprovalStepDef>)approval.Steps).Clear());
        Assert.Throws<NotSupportedException>(() => ((IList<ApprovalDef>)feature.Approvals).Clear());
        Assert.Single(replaced.Approvals);
        Assert.Equal("Catalogue.Review", approval.QualifiedName);
    }

    [Fact]
    public void Completion_bindings_are_defensively_copied_on_construction_and_with()
    {
        var inputs = new List<ApprovalInputBindingDef> { new("reason", new(ApprovalInputSourceKind.Comment)) };
        var completion = new ApprovalCompletionDef("Catalogue.Reject", inputs);
        var copy = completion with { Inputs = inputs };
        inputs.Clear();
        Assert.Equal("reason", Assert.Single(completion.Inputs).Input);
        Assert.Single(copy.Inputs);
        Assert.Throws<NotSupportedException>(() => ((IList<ApprovalInputBindingDef>)completion.Inputs).Clear());
        Assert.Null(SetToken.TryParse("$comment"));
    }

    [Fact]
    public void Resolver_kind_accepts_only_qualified_entity_input_without_output_or_event()
    {
        var resolver = new ContractDef("ManagerOf", "catalogue", ContractKind.ApproverResolver, "Catalogue.Product", null, []);
        Assert.True(resolver.HasInput);
        Assert.Null(resolver.Output);
        Assert.Throws<ArgumentException>(() => new ContractDef("R", "catalogue", ContractKind.ApproverResolver, "Product", null, []));
        Assert.Throws<ArgumentException>(() => new ContractDef("R", "catalogue", ContractKind.ApproverResolver, "Catalogue.Product", FieldType.String, []));
        Assert.Throws<ArgumentException>(() => new ContractDef("R", "catalogue", ContractKind.ApproverResolver, "Catalogue.Product", null, [], "Catalogue.Event"));
    }

    [Fact]
    public void Thresholds_are_positive_and_only_threshold_rules_carry_a_count()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ApprovalRuleDef(ApprovalRuleKind.AtLeast, 0));
        Assert.Throws<ArgumentException>(() => new ApprovalRuleDef(ApprovalRuleKind.Any, 2));
        Assert.Equal(2, ApprovalRuleDef.AtLeastCount(2).AtLeast);
    }

    [Fact]
    public void System_permission_is_distinct_from_roles_and_additions_are_source_compatible()
    {
        var command = new CommandDef("Publish", "catalogue", "Catalogue.Product", CommandKind.Custom,
            new("status", ["Draft"], "Active"), null, [], [], []);
        var property = typeof(CommandDef).GetProperty("SystemOnly");
        Assert.NotNull(property);
        Assert.Equal(false, property.GetValue(command));
        Assert.Empty(command.Roles);
        var entity = new EntityDef("catalogue", "Product", []);
        Assert.Null(entity.RenamedFrom);
        Assert.Empty(new FeatureDef("catalogue", "Catalogue", []).Approvals);
    }

    [Fact]
    public void Application_approval_types_have_no_sdk_identity_or_ui_dependency()
    {
        Assert.DoesNotContain(typeof(ApprovalDef).Assembly.GetReferencedAssemblies(), a =>
            a.Name!.StartsWith("Karu.") && a.Name != "Karu.Metamodel");
        Assert.DoesNotContain(typeof(ApprovalDef).GetProperties(), p => p.PropertyType.FullName?.Contains("Identity") == true);
    }
}
