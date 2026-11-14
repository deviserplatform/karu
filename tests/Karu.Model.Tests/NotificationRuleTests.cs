using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>A temporary copy of <c>fixtures/notifications-valid</c> that deletes itself, edited per test.</summary>
internal sealed class NotificationFixture : IDisposable
{
    public const string Catalogue = "features/catalogue/catalogue.app.yaml";
    public const string Orders = "features/orders/orders.app.yaml";
    public const string Binding = "infra/notifications.yaml";
    public const string Manifest = "app.yaml";

    public string Dir { get; } = Path.Combine(Path.GetTempPath(), "karu-notif4-" + Guid.NewGuid().ToString("N"));

    public NotificationFixture(string fixture = "notifications-valid")
    {
        var from = Path.Combine(TestPaths.Fixtures, fixture);
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            var to = Path.Combine(Dir, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }
    }

    public string Text(string file) => File.ReadAllText(Path.Combine(Dir, file));
    public void Write(string file, string text) => File.WriteAllText(Path.Combine(Dir, file), text);

    public NotificationFixture Edit(string file, string from, string to)
    {
        Assert.Contains(from, Text(file));
        Write(file, Text(file).Replace(from, to));
        return this;
    }

    /// <summary>Product gains a reference (brand), a value field (billing), a computed field that is not stored (label)
    /// and one that is (premium); Brand is a second entity whose command emits the same event; one event is unemitted.</summary>
    public NotificationFixture WithExtras()
    {
        Edit(Catalogue, "entities:\n  Product:\n    fields:\n",
            "valueObjects:\n  Address: { fields: { city: { type: string } } }\nentities:\n  Product:\n    fields:\n" +
            "      billing: { value: Address }\n      brand: { ref: Brand }\n      label: { type: string, computed: ProductLabel }\n" +
            "      premium: { type: bool, computed: IsPremium, stored: true }\n");
        Edit(Catalogue, "stateMachines:",
            "  Brand:\n    fields:\n      sku: { type: string }\n      name: { type: string }\n      price: { type: decimal, precision: 12, scale: 2 }\n" +
            "stateMachines:");
        Edit(Catalogue, "permissions:\n  Publish: [System]",
            "  RepriceBrand:\n    on: Brand\n    sets: { price: $input.price }\n    input: { price: { type: decimal, required: true, precision: 12, scale: 2 } }\n    emits: [ProductRepriced]\n" +
            "permissions:\n  Publish: [System]");
        Edit(Catalogue, "  RepriceProduct: [Manager]", "  RepriceProduct: [Manager]\n  RepriceBrand: [Manager]");
        Edit(Catalogue, "approvals:\n  ProductApproval:",
            "contracts:\n  ProductLabel: { kind: calculation, input: Product, output: string }\n" +
            "  IsPremium: { kind: calculation, input: Product, output: bool }\n" +
            "approvals:\n  ProductApproval:");
        return this;
    }

    /// <summary>Replaces the text line of <c>ProductRepricedNotice</c> (the rule on <c>ProductRepriced</c>).</summary>
    public NotificationFixture RepricedText(string messageLine) =>
        Edit(Catalogue, "    message: { key: catalogue.notifications.productRepriced, text: '{sku} costs {price} now' }", messageLine);

    public LoadedModel Load() => ModelLoader.Load(Dir);

    public List<Diagnostic> Errors(string code) =>
        Load().Diagnostics.Where(d => d.Severity == Severity.Error && d.Code == code).ToList();

    /// <summary>The one error of <paramref name="code"/> and, with it, the only error of the model, at the token.</summary>
    public Diagnostic Single(string code, string file, string token, int occurrence = 1, int extraCol = 0)
    {
        var loaded = Load();
        var errors = loaded.Diagnostics.Where(d => d.Severity == Severity.Error).ToList();
        var d = Assert.Single(errors);
        Assert.Equal(code, d.Code);
        var (line, col) = At(Text(file), token, occurrence);
        Assert.Equal((file, line, col + extraCol), (d.File, d.Line, d.Col));
        Assert.Null(MetamodelBuilder.Build(Dir).Model);
        return d;
    }

    public static (int Line, int Col) At(string text, string token, int occurrence = 1)
    {
        var offset = -1;
        for (var i = 0; i < occurrence; i++) offset = text.IndexOf(token, offset + 1, StringComparison.Ordinal);
        Assert.True(offset >= 0, $"Token {token} not found");
        return (text[..offset].Count(c => c == '\n') + 1, offset - text.LastIndexOf('\n', offset));
    }

    public void Dispose() { if (Directory.Exists(Dir)) Directory.Delete(Dir, true); }
}

/// <summary>Rules of add-notifications design D4: KARU818 (triggers), KARU819 (recipients), KARU820 (placeholders) and the
/// rule names (KARU305, KARU505), each with code, position and message.</summary>
public class NotificationRuleTests
{
    const string Cat = NotificationFixture.Catalogue;
    const string Ord = NotificationFixture.Orders;

    [Fact]
    public void Valid_fixtures_load_without_diagnostics()
    {
        using var f = new NotificationFixture();
        Assert.Empty(f.Load().Diagnostics);
        using var extras = new NotificationFixture().WithExtras();
        Assert.DoesNotContain(extras.Load().Diagnostics, d => d.Severity == Severity.Error);
    }

    // ---- KARU818 ----

    [Fact]
    public void Misspelt_event_names_the_qualified_event_and_suggests()
    {
        using var f = new NotificationFixture();
        f.Edit(Cat, "trigger: { event: ProductRepriced }", "trigger: { event: ProductRepricd }");
        Assert.Equal("No event 'Catalogue.ProductRepricd' exists (did you mean 'ProductRepriced'?).",
            f.Single(Codes.NotificationTrigger, Cat, "ProductRepricd }").Message);
    }

    [Fact]
    public void Escalation_trigger_names_the_steps_that_would_need_escalate()
    {
        using var f = new NotificationFixture();
        f.Edit(Cat, "approval: ProductApproval, event: completed", "approval: ProductApproval, event: escalated");
        Assert.Equal("No step of ProductApproval escalates; add escalate to a step (ManagerReview) to notify on escalated.",
            f.Single(Codes.NotificationTrigger, Cat, "escalated").Message);
        // the rule is left out of the metamodel (design D3) and a model with errors is never built
        Assert.Null(MetamodelBuilder.Build(f.Dir).Model);
    }

    [Fact]
    public void Unknown_step_lists_the_steps()
    {
        using var f = new NotificationFixture();
        f.Edit(Cat, "step: ManagerReview", "step: FinanceReview");
        Assert.Equal("ProductApproval has no step 'FinanceReview'; its steps are ManagerReview.",
            f.Single(Codes.NotificationTrigger, Cat, "FinanceReview").Message);
    }

    [Fact]
    public void Unknown_approval_suggests()
    {
        using var f = new NotificationFixture();
        f.Edit(Cat, "approval: ProductApproval, event: decided", "approval: ProductAproval, event: decided");
        Assert.Equal("No approval 'Catalogue.ProductAproval' exists (did you mean 'ProductApproval'?).",
            f.Single(Codes.NotificationTrigger, Cat, "ProductAproval").Message);
    }

    [Fact]
    public void Approved_is_not_an_approval_event()
    {
        using var f = new NotificationFixture();
        f.Edit(Cat, "approval: ProductApproval, event: decided", "approval: ProductApproval, event: approved");
        Assert.Equal("'approved' is not an approval event; use requested, decided, escalated or completed.",
            f.Single(Codes.NotificationTrigger, Cat, "approved").Message);
    }

    [Fact]
    public void Step_with_completed_is_refused_at_the_step()
    {
        using var f = new NotificationFixture();
        f.Edit(Cat, "approval: ProductApproval, event: completed }", "approval: ProductApproval, event: completed, step: ManagerReview }");
        Assert.Equal("step applies to requested, decided and escalated only.",
            f.Single(Codes.NotificationTrigger, Cat, "ManagerReview }", 2).Message);
    }

    [Fact]
    public void Step_on_decided_is_checked_like_requested()
    {
        using var f = new NotificationFixture();
        f.Edit(Cat, "approval: ProductApproval, event: decided }", "approval: ProductApproval, event: decided, step: ManagerReview }");
        Assert.Empty(f.Errors(Codes.NotificationTrigger));
    }

    [Fact]
    public void Step_without_an_approval_is_refused_at_the_step()
    {
        using var f = new NotificationFixture();
        f.Edit(Cat, "trigger: { event: ProductRepriced }", "trigger: { event: ProductRepriced, step: ManagerReview }");
        Assert.Equal("'step' needs an approval trigger.",
            f.Single(Codes.NotificationTrigger, Cat, "ManagerReview }", 2).Message);
    }

    [Fact]
    public void A_qualified_cross_feature_trigger_loads_and_a_misspelt_one_is_reported_qualified()
    {
        using var ok = new NotificationFixture();
        Assert.Empty(ok.Load().Diagnostics);   // orders names Catalogue.ProductRepriced and Catalogue.ProductApproval

        using var f = new NotificationFixture();
        f.Edit(Ord, "event: Catalogue.ProductRepriced", "event: Catalogue.ProductRepricd");
        Assert.Equal("No event 'Catalogue.ProductRepricd' exists (did you mean 'ProductRepriced'?).",
            f.Single(Codes.NotificationTrigger, Ord, "Catalogue.ProductRepricd").Message);
    }

    [Fact]
    public void An_unknown_feature_qualifier_is_reported_at_the_name()
    {
        using var f = new NotificationFixture();
        f.Edit(Ord, "approval: Catalogue.ProductApproval", "approval: Shop.ProductApproval");
        Assert.Equal("No approval 'Shop.ProductApproval' exists (there is no feature 'Shop').",
            f.Single(Codes.NotificationTrigger, Ord, "Shop.ProductApproval").Message);
    }

    // ---- KARU819 ----

    [Fact]
    public void Approvers_of_a_completed_run_are_refused_at_approvers()
    {
        using var f = new NotificationFixture();
        f.Edit(Cat, "to: { role: Manager }", "to: { approvers: true }");
        Assert.Equal("Approvers are told only when a step asks them; use approvers with event requested or escalated.",
            f.Single(Codes.NotificationRecipient, Cat, "approvers: true", 2).Message);
    }

    [Fact]
    public void Approvers_of_a_decided_run_and_of_an_event_are_refused()
    {
        using var f = new NotificationFixture();
        f.Edit(Cat, "to: { requester: true }", "to: { approvers: true }");
        f.Edit(Cat, "to: { role: Sales }", "to: { approvers: true }");
        Assert.Equal(2, f.Errors(Codes.NotificationRecipient).Count);
    }

    [Fact]
    public void Requester_of_an_event_is_refused_at_requester()
    {
        using var f = new NotificationFixture();
        f.Edit(Cat, "to: { role: Sales }", "to: { requester: true }");
        Assert.Equal("Only approval triggers have a requester.",
            f.Single(Codes.NotificationRecipient, Cat, "requester: true", 2).Message);
    }

    [Fact]
    public void Undeclared_role_names_the_declared_roles()
    {
        using var f = new NotificationFixture();
        f.Edit(Cat, "to: { role: Sales }", "to: { role: Buyers }");
        Assert.Equal("Role 'Buyers' is not declared in app.yaml; declared roles: Sales, Warehouse, Manager",
            f.Single(Codes.NotificationRecipient, Cat, "Buyers").Message);
    }

    [Fact]
    public void System_is_not_a_role_people_hold()
    {
        using var f = new NotificationFixture();
        f.Edit(Cat, "to: { role: Sales }", "to: { role: System }");
        Assert.Equal("System is not a role people hold; name an application role.",
            f.Single(Codes.NotificationRecipient, Cat, "role: System", 1, 6).Message);
    }

    [Fact]
    public void A_role_in_a_model_without_roles_is_refused()
    {
        using var f = new NotificationFixture();
        f.Edit(NotificationFixture.Manifest, "roles: [Sales, Warehouse, Manager]\n", "");
        var errors = f.Errors(Codes.NotificationRecipient);
        Assert.All(errors, e => Assert.Equal("This model declares no roles, so a rule cannot notify a role.", e.Message));
        Assert.Equal(["Manager", "Sales", "Warehouse"], errors.Select(e => Role(f, e)).Order(StringComparer.Ordinal).ToArray());
    }

    static string Role(NotificationFixture f, Diagnostic d) => f.Text(d.File).Split('\n')[d.Line - 1][(d.Col - 1)..].Split(' ', ',', '}')[0];

    // ---- KARU820 ----

    [Fact]
    public void Placeholder_through_a_reference_is_refused_at_the_placeholder()
    {
        using var f = new NotificationFixture().WithExtras();
        f.RepricedText("    message: { key: catalogue.notifications.productRepriced, text: 'Product {brand} awaits' }");
        f.Edit(Cat, "  RepriceBrand:\n    on: Brand\n    sets: { price: $input.price }\n    input: { price: { type: decimal, required: true, precision: 12, scale: 2 } }\n    emits: [ProductRepriced]\n", "");
        f.Edit(Cat, "  RepriceBrand: [Manager]\n", "");
        var d = f.Single(Codes.NotificationPlaceholder, Cat, "{brand}");
        Assert.Equal("'brand' is a reference; placeholders take Product's own fields (e.g. premium, sku).", d.Message);
    }

    [Fact]
    public void Stray_opening_brace_is_unclosed()
    {
        using var f = new NotificationFixture();
        f.RepricedText("    message: { key: catalogue.notifications.productRepriced, text: 'Price {price changed' }");
        Assert.Equal("The text has an unclosed '{'; placeholders are written {field}.",
            f.Single(Codes.NotificationPlaceholder, Cat, "{price changed").Message);
    }

    [Fact]
    public void A_closing_brace_without_an_opening_one_is_refused()
    {
        using var f = new NotificationFixture();
        f.RepricedText("    message: { key: catalogue.notifications.productRepriced, text: 'Price} {sku}' }");
        Assert.Equal("The text has a '}' without '{'.", f.Single(Codes.NotificationPlaceholder, Cat, "} {sku}").Message);
    }

    [Fact]
    public void An_empty_placeholder_is_refused()
    {
        using var f = new NotificationFixture();
        f.RepricedText("    message: { key: catalogue.notifications.productRepriced, text: 'Price {} now' }");
        Assert.Equal("The text has an empty '{}'; placeholders are written {field}.", f.Single(Codes.NotificationPlaceholder, Cat, "{}").Message);
    }

    [Fact]
    public void Misspelt_field_suggests_the_field()
    {
        using var f = new NotificationFixture();
        f.RepricedText("    message: { key: catalogue.notifications.productRepriced, text: 'Product {nmae} awaits' }");
        Assert.Equal("Product has no field 'nmae' (did you mean 'name'?).", f.Single(Codes.NotificationPlaceholder, Cat, "{nmae}").Message);
    }

    [Fact]
    public void Unknown_field_without_a_close_name_lists_the_fields()
    {
        using var f = new NotificationFixture();
        f.RepricedText("    message: { key: catalogue.notifications.productRepriced, text: 'Colour {colour}' }");
        Assert.Equal("Product has no field 'colour'; its fields are sku, name, price, status.",
            f.Single(Codes.NotificationPlaceholder, Cat, "{colour}").Message);
    }

    [Fact]
    public void Computed_field_that_is_not_stored_is_refused_and_a_stored_one_is_allowed()
    {
        using var f = new NotificationFixture().WithExtras();
        f.RepricedText("    message: { key: catalogue.notifications.productRepriced, text: '{label} {premium}' }");
        f.Edit(Cat, "  RepriceBrand:\n    on: Brand\n    sets: { price: $input.price }\n    input: { price: { type: decimal, required: true, precision: 12, scale: 2 } }\n    emits: [ProductRepriced]\n", "");
        f.Edit(Cat, "  RepriceBrand: [Manager]\n", "");
        Assert.Equal("'label' is computed and not stored; it has no value to show.",
            f.Single(Codes.NotificationPlaceholder, Cat, "{label}").Message);
    }

    [Fact]
    public void Id_value_parts_and_stored_fields_are_allowed()
    {
        using var f = new NotificationFixture().WithExtras();
        f.RepricedText("    message: { key: catalogue.notifications.productRepriced, text: '{id} {billing.city} {premium} {sku}' }");
        f.Edit(Cat, "  RepriceBrand:\n    on: Brand\n    sets: { price: $input.price }\n    input: { price: { type: decimal, required: true, precision: 12, scale: 2 } }\n    emits: [ProductRepriced]\n", "");
        f.Edit(Cat, "  RepriceBrand: [Manager]\n", "");
        Assert.Empty(f.Errors(Codes.NotificationPlaceholder));
    }

    [Fact]
    public void Value_part_problems_are_refused()
    {
        using var f = new NotificationFixture().WithExtras();
        f.RepricedText("    message: { key: catalogue.notifications.productRepriced, text: '{billing} {billing.cty} {sku.x}' }");
        f.Edit(Cat, "  RepriceBrand:\n    on: Brand\n    sets: { price: $input.price }\n    input: { price: { type: decimal, required: true, precision: 12, scale: 2 } }\n    emits: [ProductRepriced]\n", "");
        f.Edit(Cat, "  RepriceBrand: [Manager]\n", "");
        Assert.Equal(["'billing' is a value field; name one of its parts, e.g. {billing.city}.",
                "'billing' has no part 'cty' (did you mean 'city'?).", "'sku' is not a value field, so it has no part 'x'."],
            f.Errors(Codes.NotificationPlaceholder).Select(d => d.Message).ToArray());
    }

    [Fact]
    public void Event_emitted_on_two_entities_needs_fields_of_both()
    {
        using var f = new NotificationFixture().WithExtras();
        f.RepricedText("    message: { key: catalogue.notifications.productRepriced, text: '{sku} {status}' }");
        var d = f.Single(Codes.NotificationPlaceholder, Cat, "{status}");
        Assert.Equal("'status' is not a field of Brand, whose commands also emit ProductRepriced.", d.Message);
    }

    [Fact]
    public void Event_emitted_on_two_entities_accepts_shared_fields()
    {
        using var f = new NotificationFixture().WithExtras();
        Assert.Empty(f.Errors(Codes.NotificationPlaceholder));   // {sku} {price} exist on Product and Brand
    }

    [Fact]
    public void Unemitted_event_with_placeholders_is_refused_and_without_is_not()
    {
        using var f = new NotificationFixture();
        f.Edit(Cat, "  ProductRepriced: { fields: { sku: string, name: string, price: decimal } }",
            "  ProductRepriced: { fields: { sku: string, name: string, price: decimal } }\n  ProductArchived: { fields: { sku: string } }");
        f.Edit(Cat, "notifications:\n", "notifications:\n  ArchivedNotice:\n    trigger: { event: ProductArchived }\n    to: { role: Sales }\n" +
            "    message: { key: catalogue.notifications.archived, text: 'Archived {sku}' }\n  ArchivedPlain:\n    trigger: { event: ProductArchived }\n" +
            "    to: { role: Sales }\n    message: { key: catalogue.notifications.archivedPlain, text: 'Archived' }\n");
        var errors = f.Errors(Codes.NotificationPlaceholder);
        var d = Assert.Single(errors);
        Assert.Equal("No command emits ProductArchived, so its record fields are unknown; remove the placeholders.", d.Message);
        var (line, col) = NotificationFixture.At(f.Text(Cat), "{sku}", 1);
        Assert.Equal((Cat, line, col), (d.File, d.Line, d.Col));
    }

    [Fact]
    public void Placeholders_of_an_unresolved_trigger_are_not_checked()
    {
        using var f = new NotificationFixture();
        f.Edit(Cat, "trigger: { event: ProductRepriced }", "trigger: { event: ProductRepricd }");
        Assert.Empty(f.Errors(Codes.NotificationPlaceholder));
    }

    [Fact]
    public void Approval_placeholders_take_the_fields_of_the_approved_entity()
    {
        using var f = new NotificationFixture();
        f.Edit(Cat, "'A decision was made on {name}'", "'A decision was made on {nmae}'");
        Assert.Equal("Product has no field 'nmae' (did you mean 'name'?).",
            f.Single(Codes.NotificationPlaceholder, Cat, "{nmae}").Message);
    }

    [Fact]
    public void Cross_feature_rules_check_placeholders_against_the_event_s_entity()
    {
        using var f = new NotificationFixture();
        f.Edit(Ord, "'Price of {sku} changed'", "'Price of {number} changed'");   // Order's field, but the event is Product's
        Assert.Equal("Product has no field 'number'; its fields are sku, name, price, status.",
            f.Single(Codes.NotificationPlaceholder, Ord, "{number}").Message);
    }

    // ---- positions inside the text scalar ----

    [Fact]
    public void Position_inside_a_plain_text_scalar()
    {
        using var f = new NotificationFixture();
        f.Edit(Cat, "    message: { key: catalogue.notifications.productRepriced, text: '{sku} costs {price} now' }",
            "    message:\n      key: catalogue.notifications.productRepriced\n      text: Price of {sku} and {nmae} now");
        f.Single(Codes.NotificationPlaceholder, Cat, "{nmae}");
    }

    [Fact]
    public void Position_inside_a_single_quoted_text_with_an_escaped_quote()
    {
        using var f = new NotificationFixture();
        f.RepricedText("    message: { key: catalogue.notifications.productRepriced, text: 'It''s {sku} and {nmae}' }");
        f.Single(Codes.NotificationPlaceholder, Cat, "{nmae}");
    }

    [Fact]
    public void Position_inside_a_double_quoted_text_with_escapes()
    {
        using var f = new NotificationFixture();
        f.RepricedText("    message: { key: catalogue.notifications.productRepriced, text: \"Say \\\"{sku}\\\" and {nmae}\" }");
        f.Single(Codes.NotificationPlaceholder, Cat, "{nmae}");
    }

    [Fact]
    public void Position_inside_a_double_quoted_text_with_an_unmodelled_escape_falls_back_to_the_text_start()
    {
        using var f = new NotificationFixture();
        f.RepricedText("    message: { key: catalogue.notifications.productRepriced, text: \"Tab\\t{nmae}\" }");
        f.Single(Codes.NotificationPlaceholder, Cat, "\"Tab");
    }

    [Fact]
    public void Position_of_a_text_spanning_lines_falls_back_to_the_text_start()
    {
        using var f = new NotificationFixture();
        f.RepricedText("    message:\n      key: catalogue.notifications.productRepriced\n      text: 'first line\n        {nmae}'");
        f.Single(Codes.NotificationPlaceholder, Cat, "'first line");
    }

    [Fact]
    public void Every_stray_brace_is_positioned_separately()
    {
        using var f = new NotificationFixture();
        f.RepricedText("    message: { key: catalogue.notifications.productRepriced, text: '} {sku} {' }");
        var errors = f.Errors(Codes.NotificationPlaceholder).OrderBy(d => d.Col).ToList();
        Assert.Equal(["The text has a '}' without '{'.", "The text has an unclosed '{'; placeholders are written {field}."],
            errors.Select(d => d.Message).ToArray());
        var (line, col) = NotificationFixture.At(f.Text(Cat), "'} {sku} {'");
        Assert.Equal([(line, col + 1), (line, col + 9)], errors.Select(d => (d.Line, d.Col)).ToArray());
    }

    // ---- names (KARU305, KARU505) ----

    [Fact]
    public void Rule_name_is_checked_by_the_casing_rule()
    {
        using var f = new NotificationFixture();
        f.Edit(Cat, "  ProductDecided:\n", "  productDecided:\n");
        var d = f.Errors(Codes.NameCasing);
        Assert.Contains(d, x => x.Message == "notification name 'productDecided' must be PascalCase, e.g. ProductDecided");
    }

    [Theory]
    [InlineData("Publish", "a command")]
    [InlineData("Product", "an entity")]
    [InlineData("ProductRepriced", "an event")]
    [InlineData("ProductApproval", "an approval")]
    [InlineData("ProductList", "a page")]
    public void Rule_named_like_another_element_is_a_name_collision(string name, string kind)
    {
        using var f = new NotificationFixture();
        f.Edit(Cat, "  ProductDecided:\n", $"  {name}:\n");
        var d = Assert.Single(f.Errors(Codes.DuplicateElementName), x => x.Message.EndsWith("so rename the notification"));
        Assert.Equal($"'{name}' is already {kind} in this feature; notifications share the element namespace, so rename the notification", d.Message);
        var text = f.Text(Cat);
        var (line, col) = NotificationFixture.At(text, $"  {name}:\n    trigger: {{ approval: ProductApproval, event: decided }}");
        Assert.Equal((Cat, line, col + 2), (d.File, d.Line, d.Col));
    }

    [Fact]
    public void Rule_named_like_a_declared_page_is_a_name_collision()
    {
        using var f = new NotificationFixture();
        f.Write("features/catalogue/catalogue.ui.yaml", "pages:\n  Dashboard:\n    template: dashboard\n");
        f.Edit(Cat, "  ProductDecided:\n", "  Dashboard:\n");
        Assert.Contains(f.Errors(Codes.DuplicateElementName), x => x.Message.StartsWith("'Dashboard' is already a page"));
    }

    [Fact]
    public void Features_with_schema_errors_are_skipped()
    {
        using var f = new NotificationFixture();
        f.Edit(Cat, "trigger: { event: ProductRepriced }", "trigger: { event: ProductRepricd }\n    unknownKey: 1");
        Assert.DoesNotContain(f.Load().Diagnostics, d => d.Code == Codes.NotificationTrigger && d.File == Cat);
    }
}
