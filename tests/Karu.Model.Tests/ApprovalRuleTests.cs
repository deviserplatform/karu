using Karu.Metamodel;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>Real loader/builder fixtures; never discard diagnostics to build an approval.</summary>
internal sealed class ApprovalFixture : IDisposable
{
    public const string App = "features/catalogue/catalogue.app.yaml";
    public const string Valid = """
        entities:
          Product:
            fields:
              title: { type: string }
              price: { type: decimal }
              status: { type: enum, values: [Draft, Active], default: Draft }
        stateMachines:
          Product.status: { }
        commands:
          Publish: { on: Product, sets: { title: $input.note }, input: { note: { type: string } } }
          Reject: { on: Product, sets: { title: $input.reason }, input: { reason: { type: string, required: true } } }
        permissions:
          Publish: [System]
          Reject: [System]
        approvals:
          ProductApproval:
            on: Product
            trigger: { enters: Draft }
            steps:
              - name: Review
                approvers: { role: Manager }
                rule: any
            onApproved: Publish
            onRejected: { command: Reject, input: { reason: $comment } }
        """;

    public string Dir { get; } = Path.Combine(Path.GetTempPath(), "karu-g3-" + Guid.NewGuid().ToString("N"));
    public ApprovalFixture(string? app = null)
    {
        Write("app.yaml", "schemaVersion: 1\nname: approvals\nfeatures: [catalogue]\nroles: [Manager, Finance]\n");
        Write("infra/datasources.yaml", "default: { dialect: sqlite, file: data/app.db }\n");
        Write("infra/identity.yaml", "devIdentity: { users: [{ name: manager.dev, roles: [Manager] }] }\n");
        Write(App, app ?? Valid);
    }
    public ApprovalFixture Write(string file, string text)
    {
        var path = Path.Combine(Dir, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return this;
    }
    public string Text(string file = App) => File.ReadAllText(Path.Combine(Dir, file));
    public ApprovalFixture Edit(string from, string to)
    {
        Assert.Contains(from, Text());
        return Write(App, Text().Replace(from, to));
    }
    public LoadedModel Load() => ModelLoader.Load(Dir);
    public BuildResult Build() => MetamodelBuilder.Build(Dir);
    public void Dispose() { if (Directory.Exists(Dir)) Directory.Delete(Dir, true); }

    public static (int Line, int Col) At(string text, string token, int occurrence = 1)
    {
        var offset = -1;
        for (var i = 0; i < occurrence; i++) offset = text.IndexOf(token, offset + 1, StringComparison.Ordinal);
        Assert.True(offset >= 0, $"Token {token} not found");
        return (text[..offset].Count(c => c == '\n') + 1, offset - text.LastIndexOf('\n', offset));
    }
    public Diagnostic Error(string code, string token, int occurrence = 1, string file = App)
    {
        var loaded = Load();
        var d = Assert.Single(loaded.Diagnostics, d => d.Severity == Severity.Error && d.Code == code);
        Assert.Equal((file, At(Text(file), token, occurrence)), (d.File, (d.Line, d.Col)));
        // Both public builder paths must refuse bad input without throwing or creating a partial graph.
        Assert.Null(MetamodelBuilder.Build(loaded).Model);
        Assert.Null(Build().Model);
        return d;
    }
}

/// <summary>Allocation: KARU814 approval entity/trigger; KARU815 approver; KARU816 completion;
/// KARU817 completion input; KARU507 repeated step name; KARU505 cross-kind element collision.
/// Conditions retain KARU320–323 and invalid shapes retain schema codes.</summary>
public class ApprovalRuleTests
{
    [Theory]
    [InlineData("Manger", "did you mean 'Manager'")]
    [InlineData("System", "System")]
    [InlineData("Unknown", "declared")]
    public void Role_source_requires_a_declared_ordinary_role(string role, string message)
    {
        using var m = new ApprovalFixture().Edit("role: Manager", $"role: {role}");
        Assert.Contains(message, m.Error("KARU815", role + " }").Message);
    }

    [Theory]
    [InlineData("ManagerOf")]
    [InlineData("Catalogue.ManagerOf")]
    public void Resolver_step_loads_in_order_with_typed_condition_and_counts_as_used(string reference)
    {
        using var m = new ApprovalFixture(ApprovalFixture.Valid + "\ncontracts:\n  ManagerOf: { kind: approverResolver, input: Product }\n")
            .Edit("    onApproved:", $"      - name: Finance\n        approvers: {{ resolver: {reference} }}\n        rule: {{ atLeast: 2 }}\n        when: {{ field: price, op: ge, value: 5000.00 }}\n    onApproved:");
        var built = m.Build();
        Assert.Empty(built.Diagnostics);
        var steps = Assert.Single(built.Model!.Approvals).Steps;
        Assert.Equal(new[] { "Review", "Finance" }, steps.Select(s => s.Name));
        Assert.Equal(ApprovalRuleKind.AtLeast, steps[1].Rule.Kind);
        Assert.Equal(2, steps[1].Rule.AtLeast);
        Assert.Equal("Catalogue.ManagerOf", steps[1].Approver.Name);
        Assert.Same(built.Model.FindContract("Catalogue.ManagerOf"), steps[1].Approver.Resolver);
        Assert.NotNull(steps[1].When);
    }

    [Theory]
    [InlineData("MangerOf", "did you mean 'ManagerOf'")]
    [InlineData("Publish", "a command")]
    [InlineData("Product", "an entity")]
    [InlineData("ProductApproval", "an approval")]
    [InlineData("Orders.ManagerOf", "same-feature")]
    public void Resolver_reference_requires_an_own_feature_contract(string reference, string message)
    {
        using var m = new ApprovalFixture(ApprovalFixture.Valid + "\ncontracts:\n  ManagerOf: { kind: approverResolver, input: Product }\n")
            .Edit("role: Manager", $"resolver: {reference}");
        Assert.Contains(message, m.Error("KARU815", reference + " }").Message);
    }

    [Theory]
    [InlineData("rule", "Product", "approverResolver")]
    [InlineData("approverResolver", "Other", "input")]
    public void Resolver_kind_and_input_must_match(string kind, string input, string message)
    {
        using var m = new ApprovalFixture(ApprovalFixture.Valid + $"\ncontracts:\n  ManagerOf: {{ kind: {kind}, input: {input} }}\n")
            .Edit("entities:\n", "entities:\n  Other: { fields: { title: { type: string } } }\n")
            .Edit("role: Manager", "resolver: ManagerOf");
        Assert.Contains(message, m.Error("KARU815", "ManagerOf }").Message);
    }

    [Fact]
    public void Trigger_and_wrong_resolver_report_both_positioned_errors_without_builder_exceptions()
    {
        using var m = new ApprovalFixture(ApprovalFixture.Valid + "\ncontracts:\n  ManagerOf: { kind: rule, input: Product }\n")
            .Edit("enters: Draft", "enters: Drft").Edit("role: Manager", "resolver: ManagerOf");
        var errors = m.Load().Diagnostics.Where(d => d.Severity == Severity.Error).ToArray();
        Assert.Equal(new[] { "KARU814", "KARU815" }, errors.Select(d => d.Code));
        Assert.Equal(ApprovalFixture.At(m.Text(), "Drft"), (errors[0].Line, errors[0].Col));
        Assert.Equal(ApprovalFixture.At(m.Text(), "ManagerOf }"), (errors[1].Line, errors[1].Col));
        Assert.Null(m.Build().Model);
    }

    [Theory]
    [InlineData("onApproved")]
    [InlineData("onRejected")]
    public void Completion_requires_a_known_command_and_offers_did_you_mean(string completion)
    {
        using var m = new ApprovalFixture().Edit(completion + (completion == "onApproved" ? ": Publish" : ": { command: Reject, input: { reason: $comment } }"),
            completion + ": Publsh");
        Assert.Contains("did you mean 'Publish'", m.Error("KARU816", "Publsh").Message);
    }

    [Theory]
    [InlineData("Product", "an entity")]
    [InlineData("ProductApproval", "an approval")]
    [InlineData("MissingFeature.Publish", "feature")]
    public void Completion_wrong_kind_or_unknown_feature_is_positioned(string target, string message)
    {
        using var m = new ApprovalFixture().Edit("onApproved: Publish", "onApproved: " + target);
        Assert.Contains(message, m.Error("KARU816", target + "\n", occurrence: target == "Product" ? 2 : 1).Message);
    }

    [Theory]
    [InlineData("[Manager]")]
    [InlineData("[]")]
    [InlineData("[System, Manager]")]
    public void Completion_requires_exact_System_permission(string permission)
    {
        using var m = new ApprovalFixture().Edit("Publish: [System]", "Publish: " + permission);
        Assert.Contains("[System]", m.Error("KARU816", "Publish\n    onRejected").Message);
    }

    [Fact]
    public void Completion_requires_a_custom_command_not_standard_CRUD()
    {
        using var m = new ApprovalFixture().Edit("Publish: { on: Product, sets: { title: $input.note }, input: { note: { type: string } } }",
            "Publish: { on: Product, kind: update }");
        Assert.Contains("custom command", m.Error("KARU816", "Publish\n    onRejected").Message);
        Assert.Contains(m.Load().Diagnostics, d => d.Code == Codes.PermissionTarget);
    }

    [Fact]
    public void Completion_requires_the_approval_entity()
    {
        using var m = new ApprovalFixture().Edit("entities:\n", "entities:\n  Other: { fields: { title: { type: string } } }\n")
            .Edit("Publish: { on: Product", "Publish: { on: Other");
        Assert.Contains("same entity", m.Error("KARU816", "Publish\n    onRejected").Message);
    }

    [Fact]
    public void Qualified_completion_can_name_another_features_System_command_on_the_same_entity()
    {
        using var m = new ApprovalFixture().Edit("onApproved: Publish", "onApproved: Orders.Finish");
        m.Write("app.yaml", m.Text("app.yaml").Replace("[catalogue]", "[catalogue, orders]"));
        m.Write("features/orders/orders.app.yaml", "commands:\n  Finish: { on: Catalogue.Product, sets: { title: $input.note }, input: { note: { type: string } } }\npermissions:\n  Finish: [System]\n");
        var built = m.Build();
        Assert.Empty(built.Diagnostics);
        Assert.Equal("Orders.Finish", Assert.Single(built.Model!.Approvals).OnApproved.Command);
    }

    [Theory]
    [InlineData("{ command: Reject }", "onRejected")]
    [InlineData("Reject", "onRejected")]
    public void Every_required_completion_input_must_be_bound(string completion, string token)
    {
        using var m = new ApprovalFixture().Edit("{ command: Reject, input: { reason: $comment } }", completion);
        Assert.Contains("required input 'reason'", m.Error("KARU817", token + ":").Message);
    }

    [Fact]
    public void Unknown_completion_input_is_positioned_with_did_you_mean()
    {
        using var m = new ApprovalFixture().Edit("input: { reason: $comment }", "input: { reasn: $comment }");
        var diagnostics = m.Load().Diagnostics.Where(d => d.Code == "KARU817").ToArray();
        Assert.Equal(2, diagnostics.Length); // unknown binding and still-unbound required reason
        Assert.Contains(diagnostics, d => d.Message.Contains("did you mean 'reason'", StringComparison.Ordinal)
            && (d.Line, d.Col) == ApprovalFixture.At(m.Text(), "reasn:"));
        Assert.Null(m.Build().Model);
    }

    [Theory]
    [InlineData("int")]
    [InlineData("decimal")]
    [InlineData("bool")]
    [InlineData("date")]
    [InlineData("datetime")]
    [InlineData("enum, values: [Draft, Active]")]
    public void Comment_binding_targets_only_string_inputs(string type)
    {
        using var m = new ApprovalFixture().Edit("reason: { type: string, required: true }", $"reason: {{ type: {type}, required: true }}")
            .Edit("title: $input.reason", "title: $input.note")
            .Edit("input: { reason: {", "input: { note: { type: string }, reason: {");
        Assert.Contains("string input", m.Error("KARU817", "$comment").Message);
    }

    [Fact]
    public void Comment_binding_cannot_target_a_reference_input()
    {
        using var m = new ApprovalFixture().Edit("reason: { type: string, required: true }", "reason: { ref: Product, required: true }")
            .Edit("title: $input.reason", "title: $input.note")
            .Edit("input: { reason: {", "input: { note: { type: string }, reason: {");
        Assert.Contains("string input", m.Error("KARU817", "$comment").Message);
    }

    [Fact]
    public void Comment_is_not_a_general_command_sets_token()
    {
        using var m = new ApprovalFixture().Edit("title: $input.note", "title: $comment");
        Assert.Contains("$comment", m.Error(Codes.BadPattern, "$comment").Message);
    }

    [Theory]
    [InlineData("Product", "entity")]
    [InlineData("Publish", "command")]
    [InlineData("AllProducts", "query")]
    [InlineData("ManagerOf", "contract")]
    [InlineData("Changed", "event")]
    [InlineData("ProductList", "page")]
    [InlineData("ProductDetail", "page")]
    [InlineData("ProductCreate", "page")]
    [InlineData("ReviewList", "page")]
    public void Approval_names_share_the_feature_element_namespace(string name, string kind)
    {
        using var m = new ApprovalFixture(ApprovalFixture.Valid + "\nqueries:\n  AllProducts: { from: Product, select: [title] }\ncontracts:\n  ManagerOf: { kind: approverResolver, input: Product }\nevents:\n  Changed: {}\n")
            .Edit("ProductApproval:", name + ":");
        m.Write("features/catalogue/catalogue.ui.yaml", "pages:\n  ReviewList: { template: list, grid: { query: AllProducts } }\n");
        var d = m.Error(Codes.DuplicateElementName, name + ":\n    on:");
        Assert.Contains(kind, d.Message);
        Assert.Contains("approval", d.Message);
    }

    [Fact]
    public void Approval_name_duplicate_key_is_not_silently_overwritten()
    {
        using var m = new ApprovalFixture().Edit("  ProductApproval:\n", "  ProductApproval: {}\n  ProductApproval:\n");
        var d = Assert.Single(m.Load().Diagnostics, d => d.Code == Codes.DuplicateKey);
        Assert.Equal(ApprovalFixture.At(m.Text(), "ProductApproval:", 2), (d.Line, d.Col));
        Assert.Null(m.Build().Model);
    }

    [Fact]
    public void Step_names_must_be_unique_within_the_definition()
    {
        using var m = new ApprovalFixture().Edit("    onApproved:", "      - name: Review\n        approvers: { role: Finance }\n        rule: all\n    onApproved:");
        Assert.Contains("Review", m.Error("KARU507", "Review", occurrence: 2).Message);
    }

    [Theory]
    [InlineData("{ field: prce, op: ge, value: 100 }", "KARU320", "prce")]
    [InlineData("{ field: price, op: ge, value: nope }", "KARU322", "nope")]
    [InlineData("{ field: price, op: eq, value: { param: threshold } }", "KARU323", "threshold")]
    public void Step_conditions_are_validated_before_builder_conversion(string condition, string code, string token)
    {
        using var m = new ApprovalFixture().Edit("rule: any", "rule: any\n        when: " + condition);
        var loaded = m.Load();
        var d = Assert.Single(loaded.Diagnostics, d => d.Code == code);
        Assert.Equal(ApprovalFixture.App, d.File);
        Assert.True(d.Line > 0 && d.Col > 0);
        Assert.Contains(token, d.Message);
        Assert.Null(MetamodelBuilder.Build(loaded).Model);
        Assert.Null(m.Build().Model);
    }

    [Fact]
    public void Nonstored_calculation_is_not_available_in_step_conditions()
    {
        using var m = new ApprovalFixture(ApprovalFixture.Valid + "\ncontracts:\n  PriceScore: { kind: calculation, input: Product, output: decimal }\n")
            .Edit("price: { type: decimal }", "price: { type: decimal, computed: PriceScore }")
            .Edit("rule: any", "rule: any\n        when: { field: price, op: ge, value: 100 }");
        Assert.Contains("calculated on read", m.Error(Codes.NotStoredInQuery, "price, op:").Message);
    }

    [Fact]
    public void Threshold_outside_the_runtime_integer_range_is_a_positioned_schema_error_not_a_builder_crash()
    {
        using var m = new ApprovalFixture().Edit("rule: any", "rule: { atLeast: 2147483648 }");
        m.Error(Codes.OutOfRange, "2147483648");
    }

    [Fact]
    public void Ordered_fixture_builds_all_rules_and_resolver_without_unused_warning()
    {
        var built = MetamodelBuilder.Build(Path.Combine(TestPaths.Fixtures, "approval-valid"));
        Assert.Empty(built.Diagnostics);
        var approval = Assert.Single(built.Model!.Approvals);
        Assert.Equal(new[] { "Review", "ResolverReview", "Finance" }, approval.Steps.Select(s => s.Name));
        Assert.Equal(new[] { ApprovalRuleKind.Any, ApprovalRuleKind.All, ApprovalRuleKind.AtLeast }, approval.Steps.Select(s => s.Rule.Kind));
        Assert.NotNull(approval.Steps[1].When);
        Assert.NotNull(approval.Steps[2].When);
        Assert.Equal("Legacy.ItemApproval", approval.RenamedFrom);
        Assert.Equal("Catalogue.ManagerOf", approval.Steps[1].Approver.Resolver!.QualifiedName);
        Assert.All(built.Model.Commands, c => { Assert.True(c.SystemOnly); Assert.Empty(c.Roles); });
    }

    [Fact]
    public void Approval_diagnostic_allocations_are_documented_and_do_not_overlap_existing_codes()
    {
        Assert.Equal("KARU314", Codes.RegistryRenameHint);
        Assert.Equal("KARU507", Codes.DuplicateApprovalStep);
        Assert.Equal("KARU813", Codes.SystemPermission);
        Assert.Equal("KARU814", Codes.ApprovalTarget);
        Assert.Equal("KARU815", Codes.ApprovalApprover);
        Assert.Equal("KARU816", Codes.ApprovalCompletion);
        Assert.Equal("KARU817", Codes.ApprovalInput);
        var all = typeof(Codes).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
            .Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!).ToArray();
        Assert.Equal(all.Length, all.Distinct(StringComparer.Ordinal).Count());
    }

    [Theory]
    [InlineData("input: { reason: $comment }", "input: { reason: $input.reason }")]
    [InlineData("rule: any", "rule: any\n        delegate: { to: { role: Admin } }")]
    [InlineData("rule: any", "rule: any\n        delegation: true")]
    [InlineData("rule: any", "rule: any\n        reassignment: true")]
    [InlineData("rule: any", "rule: { atLeast: 0 }")]
    [InlineData("approvers: { role: Manager }", "approvers: { role: Manager, resolver: ManagerOf }")]
    [InlineData("approvers: { role: Manager }", "approvers: {}")]
    public void Public_load_and_build_return_positioned_shape_diagnostics_without_exceptions(string from, string to)
    {
        using var m = new ApprovalFixture().Edit(from, to);
        var loaded = m.Load();
        Assert.True(loaded.HasErrors);
        Assert.All(loaded.Diagnostics, d => { Assert.True(d.Line > 0 && d.Col > 0); });
        Assert.Null(MetamodelBuilder.Build(loaded).Model);
        Assert.Null(m.Build().Model);
    }

    [Fact]
    public void Valid_approval_loads_end_to_end_with_System_completion_and_comment_input()
    {
        using var m = new ApprovalFixture();
        var result = m.Build();
        Assert.Empty(result.Diagnostics);
        var a = Assert.Single(result.Model!.Approvals);
        Assert.Equal(("Catalogue.ProductApproval", "Catalogue.Product", "status", "Draft"),
            (a.QualifiedName, a.Entity, a.TriggerField, a.TriggerState));
        var step = Assert.Single(a.Steps);
        Assert.Equal(("Review", ApprovalRuleKind.Any, ApprovalApproverKind.Role, "Manager"),
            (step.Name, step.Rule.Kind, step.Approver.Kind, step.Approver.Name));
        Assert.Equal("Catalogue.Publish", a.OnApproved.Command);
        Assert.Equal("reason", Assert.Single(a.OnRejected.Inputs).Input);
        Assert.Equal(ApprovalInputSourceKind.Comment, a.OnRejected.Inputs[0].Source.Kind);
        Assert.True(result.Model.FindCommand("catalogue", "Reject")!.SystemOnly);
    }

    [Theory]
    [InlineData("Prodct", "did you mean 'Product'")]
    [InlineData("Publish", "a command")]
    [InlineData("ProductApproval", "an approval")]
    [InlineData("Missing", "entity")]
    [InlineData("Orders.Order", "own feature")]
    public void On_requires_an_own_feature_entity(string target, string message)
    {
        using var m = new ApprovalFixture().Edit("on: Product\n    trigger:", $"on: {target}\n    trigger:");
        Assert.Contains(message, m.Error("KARU814", target + "\n    trigger:").Message);
    }

    [Fact]
    public void Approval_entity_must_have_a_state_machine()
    {
        using var m = new ApprovalFixture().Edit("stateMachines:\n  Product.status: { }\n", "");
        Assert.Contains("exactly one state machine", m.Error("KARU814", "Product\n    trigger:").Message);
    }

    [Fact]
    public void Ambiguous_state_machines_are_rejected_instead_of_guessing_a_field()
    {
        using var m = new ApprovalFixture()
            .Edit("price: { type: decimal }", "price: { type: decimal }\n      review: { type: enum, values: [Draft, Active], default: Draft }")
            .Edit("Product.status: { }", "Product.status: { }\n  Product.review: { }");
        Assert.Contains("exactly one state machine", m.Error("KARU814", "Product\n    trigger:").Message);
    }

    [Fact]
    public void Unknown_trigger_is_positioned_with_did_you_mean()
    {
        using var m = new ApprovalFixture().Edit("enters: Draft", "enters: Drft");
        Assert.Contains("did you mean 'Draft'", m.Error("KARU814", "Drft").Message);
    }
}
