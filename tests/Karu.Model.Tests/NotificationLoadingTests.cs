using Karu.Metamodel;
using Karu.Metamodel.Infra;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>Loading and building notification rules and infra/notifications.yaml (add-notifications group 1). The
/// semantic checks (KARU707, KARU818-820) belong to the model rules of group 4.</summary>
public class NotificationLoadingTests
{
    const string Catalogue = "features/catalogue/catalogue.app.yaml";
    const string Orders = "features/orders/orders.app.yaml";
    const string Binding = "infra/notifications.yaml";

    static string Fixture(string name) => Path.Combine(TestPaths.Fixtures, name);

    /// <summary>A temporary copy of a fixture that deletes itself.</summary>
    sealed class Temp : IDisposable
    {
        public string Dir { get; } = Path.Combine(Path.GetTempPath(), "karu-notif-" + Guid.NewGuid().ToString("N"));

        public Temp(string fixture)
        {
            var from = Fixture(fixture);
            foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                var to = Path.Combine(Dir, Path.GetRelativePath(from, file));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(file, to);
            }
        }

        public string Text(string file) => File.ReadAllText(Path.Combine(Dir, file));

        public Temp Edit(string file, string from, string to)
        {
            Assert.Contains(from, Text(file));
            File.WriteAllText(Path.Combine(Dir, file), Text(file).Replace(from, to));
            return this;
        }

        public Temp Write(string file, string text)
        {
            var path = Path.Combine(Dir, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
            return this;
        }

        public void Dispose() { if (Directory.Exists(Dir)) Directory.Delete(Dir, true); }
    }

    static BuildResult BuildValid()
    {
        var result = MetamodelBuilder.Build(Fixture("notifications-valid"));
        Assert.Empty(result.Diagnostics);
        return result;
    }

    // ---- rules ----

    [Fact]
    public void Sample_rule_loads()
    {
        var model = BuildValid().Model!;
        var rule = Assert.Single(model.Features[0].Notifications, n => n.Name == "ProductAwaitsApproval");
        Assert.Equal("Catalogue.ProductAwaitsApproval", rule.QualifiedName);
        Assert.Equal("catalogue", rule.Feature);
        Assert.Equal(NotificationTriggerKind.Approval, rule.Trigger.Kind);
        Assert.Equal("Catalogue.ProductApproval", rule.Trigger.Source);
        Assert.Equal(ApprovalNotificationEvent.Requested, rule.Trigger.ApprovalEvent);
        Assert.Equal("ManagerReview", rule.Trigger.Step);
        Assert.Equal(NotificationRecipientKind.Approvers, rule.To.Kind);
        Assert.Null(rule.To.Role);
        Assert.Equal(new Label("catalogue.notifications.productAwaitsApproval", "Product {sku} ({name}) awaits your approval"), rule.Message);
        Assert.Equal(["sku", "name"], rule.Placeholders);
        Assert.Null(rule.RenamedFrom);
    }

    [Fact]
    public void Rules_of_every_trigger_and_recipient_kind_build_in_declaration_order()
    {
        var model = BuildValid().Model!;
        Assert.Equal(["Catalogue.ProductAwaitsApproval", "Catalogue.ProductDecided", "Catalogue.ProductApprovalDone",
                "Catalogue.ProductRepricedNotice", "Orders.RepriceSeenInOrders", "Orders.ProductApprovalSeenInOrders"],
            model.Notifications.Select(n => n.QualifiedName));

        var decided = model.Notifications.Single(n => n.Name == "ProductDecided");
        Assert.Equal((NotificationTriggerKind.Approval, ApprovalNotificationEvent.Decided, (string?)null),
            (decided.Trigger.Kind, decided.Trigger.ApprovalEvent!.Value, decided.Trigger.Step));
        Assert.Equal((NotificationRecipientKind.Requester, (string?)null), (decided.To.Kind, decided.To.Role));

        var done = model.Notifications.Single(n => n.Name == "ProductApprovalDone");
        Assert.Equal(ApprovalNotificationEvent.Completed, done.Trigger.ApprovalEvent);
        Assert.Equal((NotificationRecipientKind.Role, "Manager"), (done.To.Kind, done.To.Role));
        Assert.Equal("Catalogue.ProductFinished", done.RenamedFrom);

        var repriced = model.Notifications.Single(n => n.Name == "ProductRepricedNotice");
        Assert.Equal((NotificationTriggerKind.Event, "Catalogue.ProductRepriced", (ApprovalNotificationEvent?)null),
            (repriced.Trigger.Kind, repriced.Trigger.Source, repriced.Trigger.ApprovalEvent));
        Assert.Equal((NotificationRecipientKind.Role, "Sales"), (repriced.To.Kind, repriced.To.Role));
    }

    [Fact]
    public void Cross_feature_triggers_keep_their_qualified_names_and_own_feature_names_get_the_qualifier()
    {
        var model = BuildValid().Model!;
        // orders names the catalogue event and approval by qualified name
        Assert.Equal("Catalogue.ProductRepriced", model.Notifications.Single(n => n.Name == "RepriceSeenInOrders").Trigger.Source);
        Assert.Equal("Catalogue.ProductApproval", model.Notifications.Single(n => n.Name == "ProductApprovalSeenInOrders").Trigger.Source);
        // catalogue names its own event and approval unqualified
        Assert.Equal("Catalogue.ProductRepriced", model.Notifications.Single(n => n.Name == "ProductRepricedNotice").Trigger.Source);
        Assert.Equal("Catalogue.ProductApproval", model.Notifications.Single(n => n.Name == "ProductAwaitsApproval").Trigger.Source);
        // so one event is found across features, in model order
        Assert.Equal(["Catalogue.ProductRepricedNotice", "Orders.RepriceSeenInOrders"],
            model.NotificationsOnEvent("Catalogue.ProductRepriced").Select(n => n.QualifiedName));
        Assert.Equal(["Catalogue.ProductAwaitsApproval", "Orders.ProductApprovalSeenInOrders"],
            model.NotificationsOnApproval("Catalogue.ProductApproval", ApprovalNotificationEvent.Requested).Select(n => n.QualifiedName));
        Assert.Equal(["Catalogue.ProductApprovalDone"],
            model.NotificationsOnApproval("Catalogue.ProductApproval", ApprovalNotificationEvent.Completed).Select(n => n.QualifiedName));
    }

    [Fact]
    public void Placeholders_are_the_field_names_in_text_order_each_once()
    {
        var model = BuildValid().Model!;
        // '{name} is done; {price} again {name}'
        Assert.Equal(["name", "price"], model.Notifications.Single(n => n.Name == "ProductApprovalDone").Placeholders);
        Assert.Equal(["sku", "price"], model.Notifications.Single(n => n.Name == "ProductRepricedNotice").Placeholders);
        Assert.Empty(model.Notifications.Single(n => n.Name == "ProductApprovalSeenInOrders").Placeholders);
    }

    [Fact]
    public void A_value_part_placeholder_is_kept_as_written()
    {
        using var t = new Temp("notifications-valid");
        t.Edit(Catalogue, "'{sku} costs {price} now'", "'{billing.city} {price} {id}'");
        // the placeholder is valid only when the entity has the value part (KARU820, group 4)
        t.Edit(Catalogue, "entities:\n  Product:\n    fields:\n",
            "valueObjects:\n  Address: { fields: { city: { type: string } } }\nentities:\n  Product:\n    fields:\n      billing: { value: Address }\n");
        var rule = MetamodelBuilder.Build(t.Dir).Model!.Notifications.Single(n => n.Name == "ProductRepricedNotice");
        Assert.Equal(["billing.city", "price", "id"], rule.Placeholders);
    }

    [Fact]
    public void A_model_without_notifications_builds_exactly_as_before()
    {
        foreach (var fixture in new[] { "valid", "approval-valid", "identity-pilot" })
        {
            var result = MetamodelBuilder.Build(Fixture(fixture));
            Assert.False(result.HasErrors);
            Assert.All(result.Model!.Features, f => Assert.Empty(f.Notifications));
            Assert.Empty(result.Model.Notifications);
            Assert.Empty(result.Model.NotificationsOnEvent("Catalogue.ProductRepriced"));
            Assert.Same(NotificationBindingDef.Default, result.Notifications);
        }
    }

    [Fact]
    public void A_notifications_key_does_not_change_other_parts_of_the_model()
    {
        var withRules = BuildValid().Model!;
        var without = MetamodelBuilder.Build(Fixture("notifications-nobinding")).Model!;
        Assert.Equal(without.Features[0].Entities.Select(e => e.QualifiedName), withRules.Features[0].Entities.Select(e => e.QualifiedName));
        Assert.Equal(without.Features[0].Approvals.Select(a => a.QualifiedName), withRules.Features[0].Approvals.Select(a => a.QualifiedName));
        Assert.Equal(without.Features[0].Events.Select(e => e.QualifiedName), withRules.Features[0].Events.Select(e => e.QualifiedName));
    }

    // ---- binding ----

    [Fact]
    public void Sample_binding()
    {
        var loaded = ModelLoader.Load(Fixture("notifications-valid"));
        Assert.Empty(loaded.Diagnostics);
        Assert.NotNull(loaded.Notifications);
        Assert.Equal(Binding, loaded.Notifications!.Path);

        var binding = MetamodelBuilder.Build(loaded).Notifications;
        Assert.Equal([("inApp", "InAppChannel"), ("log", "LogChannel")], binding.Channels.Select(c => (c.Name, c.Adapter)));
        Assert.Equal(["inApp", "log"], binding.Defaults);
        Assert.Equal("inApp", binding.InApp!.Name);
    }

    [Fact]
    public void No_binding_file()
    {
        var loaded = ModelLoader.Load(Fixture("notifications-nobinding"));
        Assert.Empty(loaded.Diagnostics);
        Assert.Null(loaded.Notifications);
        var result = MetamodelBuilder.Build(loaded);
        Assert.NotEmpty(result.Model!.Notifications);
        var binding = result.Notifications;
        Assert.Equal([("inApp", "InAppChannel")], binding.Channels.Select(c => (c.Name, c.Adapter)));
        Assert.Equal(["inApp"], binding.Defaults);
        Assert.Same(NotificationBindingDef.Default, binding);
    }

    [Fact]
    public void Binding_channels_and_defaults_keep_file_order()
    {
        using var t = new Temp("notifications-valid");
        t.Write(Binding, "channels:\n  log: { adapter: LogChannel }\n  mail: { adapter: SmtpChannel }\n  bell: { adapter: InAppChannel }\ndefaults: { channels: [bell, mail, log] }\n");
        var binding = MetamodelBuilder.Build(t.Dir).Notifications;
        Assert.Equal(["log", "mail", "bell"], binding.Channels.Select(c => c.Name));
        Assert.Equal(["bell", "mail", "log"], binding.Defaults);
        Assert.Equal("bell", binding.InApp!.Name);
    }

    [Fact]
    public void Misspelt_key_in_the_binding_file_is_a_positioned_schema_error()
    {
        using var t = new Temp("notifications-valid");
        t.Write(Binding, "channels:\n  inApp: { adapter: InAppChannel }\ndefault: { channels: [inApp] }\n");
        var loaded = ModelLoader.Load(t.Dir);
        var d = Assert.Single(loaded.Diagnostics, x => x.Code == Codes.UnknownKey);
        Assert.Equal(Severity.Error, d.Severity);
        Assert.Equal((Binding, 3, 1), (d.File, d.Line, d.Col));
        Assert.Contains("Allowed keys: channels, defaults", d.Message);
        Assert.Contains("Did you mean 'defaults'?", d.Message);
        Assert.True(loaded.HasErrors);
        Assert.Null(MetamodelBuilder.Build(loaded).Model);
    }

    [Fact]
    public void Settings_in_the_binding_file_are_an_error_listing_adapter()
    {
        using var t = new Temp("notifications-valid");
        t.Write(Binding, "channels:\n  inApp: { adapter: InAppChannel }\n  smtp: { adapter: SmtpChannel, settings: { host: smtp.local } }\ndefaults: { channels: [inApp, smtp] }\n");
        var d = Assert.Single(ModelLoader.Load(t.Dir).Diagnostics);
        Assert.Equal((Binding, 3, 33, Codes.UnknownKey), (d.File, d.Line, d.Col, d.Code));
        Assert.EndsWith("Allowed keys: adapter", d.Message);
    }

    [Fact]
    public void Rule_schema_errors_are_positioned_in_the_application_file()
    {
        using var t = new Temp("notifications-valid");
        t.Edit(Catalogue, "to: { approvers: true }", "to: { role: Manager, requester: true }");
        var loaded = ModelLoader.Load(t.Dir);
        var d = Assert.Single(loaded.Diagnostics);
        Assert.Equal(Catalogue, d.File);
        Assert.Contains("exactly one of role, approvers, requester", d.Message);
        Assert.Null(MetamodelBuilder.Build(loaded).Model);
    }

    [Fact]
    public void An_invalid_yaml_binding_file_fails_loading_with_its_own_path()
    {
        using var t = new Temp("notifications-valid");
        t.Write(Binding, "channels: [unclosed\n");
        var loaded = ModelLoader.Load(t.Dir);
        Assert.True(loaded.HasErrors);
        Assert.All(loaded.Diagnostics.Where(d => d.Severity == Severity.Error), d => Assert.Equal(Binding, d.File));
    }

    // ---- the builder never throws on semantically invalid input; the model rules (group 4/5) report it ----

    /// <summary>Loads, drops the errors a later rule would report, and builds: the builder must cope with what the
    /// schema accepts but the rules refuse.</summary>
    static BuildResult BuildIgnoringErrors(string dir)
    {
        var loaded = ModelLoader.Load(dir);
        Assert.DoesNotContain(loaded.Diagnostics, d => d.Code is Codes.UnknownKey or Codes.MissingRequired or Codes.WrongType);
        loaded.Diagnostics.Clear();
        return MetamodelBuilder.Build(loaded);
    }

    [Fact]
    public void Unknown_event_and_approval_are_resolved_but_not_looked_up()
    {
        using var t = new Temp("notifications-valid");
        t.Edit(Catalogue, "trigger: { event: ProductRepriced }", "trigger: { event: ProductRepricd }")
         .Edit(Catalogue, "approval: ProductApproval, event: decided", "approval: ProductAproval, event: decided");
        var model = BuildIgnoringErrors(t.Dir).Model!;
        Assert.Equal("Catalogue.ProductRepricd", model.Notifications.Single(n => n.Name == "ProductRepricedNotice").Trigger.Source);
        Assert.Equal("Catalogue.ProductAproval", model.Notifications.Single(n => n.Name == "ProductDecided").Trigger.Source);
    }

    [Fact]
    public void An_unknown_approval_event_leaves_the_rule_out()
    {
        using var t = new Temp("notifications-valid");
        t.Edit(Catalogue, "approval: ProductApproval, event: decided", "approval: ProductApproval, event: escalated");
        var model = BuildIgnoringErrors(t.Dir).Model!;
        Assert.DoesNotContain(model.Notifications, n => n.Name == "ProductDecided");
        Assert.Equal(5, model.Notifications.Count());
    }

    [Fact]
    public void A_step_on_an_event_trigger_is_dropped_and_a_step_on_completed_is_kept()
    {
        using var t = new Temp("notifications-valid");
        t.Edit(Catalogue, "trigger: { event: ProductRepriced }", "trigger: { event: ProductRepriced, step: ManagerReview }")
         .Edit(Catalogue, "approval: ProductApproval, event: completed", "approval: ProductApproval, event: completed, step: ManagerReview");
        var model = BuildIgnoringErrors(t.Dir).Model!;
        Assert.Null(model.Notifications.Single(n => n.Name == "ProductRepricedNotice").Trigger.Step);
        Assert.Equal("ManagerReview", model.Notifications.Single(n => n.Name == "ProductApprovalDone").Trigger.Step);
    }

    [Fact]
    public void Recipients_that_the_rules_refuse_still_build()
    {
        using var t = new Temp("notifications-valid");
        t.Edit(Catalogue, "to: { requester: true }", "to: { role: Buyers }")
         .Edit(Catalogue, "trigger: { event: ProductRepriced }\n    to: { role: Sales }", "trigger: { event: ProductRepriced }\n    to: { requester: true }")
         .Edit(Catalogue, "trigger: { approval: ProductApproval, event: completed }\n    to: { role: Manager }", "trigger: { approval: ProductApproval, event: completed }\n    to: { approvers: true }");
        var model = BuildIgnoringErrors(t.Dir).Model!;
        Assert.Equal("Buyers", model.Notifications.Single(n => n.Name == "ProductDecided").To.Role);
        Assert.Equal(NotificationRecipientKind.Requester, model.Notifications.Single(n => n.Name == "ProductRepricedNotice").To.Kind);
        Assert.Equal(NotificationRecipientKind.Approvers, model.Notifications.Single(n => n.Name == "ProductApprovalDone").To.Kind);
    }

    [Theory]
    [InlineData("'{sku} costs {price} now'", "'{brand} {nmae} {sku'", new[] { "brand", "nmae" })]
    [InlineData("'{sku} costs {price} now'", "'} stray { and {} and {a}{a}'", new[] { "a" })]
    [InlineData("'{sku} costs {price} now'", "'{{sku}}'", new[] { "sku" })]
    [InlineData("'{sku} costs {price} now'", "'no placeholders'", new string[0])]
    public void Bad_placeholders_are_taken_as_written_and_never_throw(string from, string to, string[] expected)
    {
        using var t = new Temp("notifications-valid");
        t.Edit(Catalogue, from, to);
        var rule = BuildIgnoringErrors(t.Dir).Model!.Notifications.Single(n => n.Name == "ProductRepricedNotice");
        Assert.Equal(expected, rule.Placeholders);
    }

    [Fact]
    public void An_unbound_default_and_a_missing_in_app_channel_build_the_binding_as_written()
    {
        using var t = new Temp("notifications-valid");
        t.Write(Binding, "channels:\n  log: { adapter: LogChannel }\n  log2: { adapter: LogChannel }\ndefaults: { channels: [email, log, log] }\n");
        var result = BuildIgnoringErrors(t.Dir);
        Assert.NotNull(result.Model);
        Assert.Equal(["log", "log2"], result.Notifications.Channels.Select(c => c.Name));
        Assert.Equal(["email", "log", "log"], result.Notifications.Defaults);
        Assert.Null(result.Notifications.InApp);
        Assert.Null(result.Notifications.Find("email"));
    }

    [Fact]
    public void Two_channels_bound_to_the_in_app_adapter_build_and_the_first_is_the_in_app_channel()
    {
        using var t = new Temp("notifications-valid");
        t.Write(Binding, "channels:\n  inApp: { adapter: InAppChannel }\n  bell: { adapter: InAppChannel }\ndefaults: { channels: [inApp] }\n");
        var result = BuildIgnoringErrors(t.Dir);
        Assert.Equal(["inApp", "bell"], result.Notifications.Channels.Select(c => c.Name));
        Assert.Equal("inApp", result.Notifications.InApp!.Name);
    }

    [Fact]
    public void A_build_with_errors_still_has_the_default_binding()
    {
        using var t = new Temp("notifications-valid");
        t.Edit(Catalogue, "to: { approvers: true }", "to: {}");
        var result = MetamodelBuilder.Build(t.Dir);
        Assert.Null(result.Model);
        Assert.Same(NotificationBindingDef.Default, result.Notifications);
    }
}
