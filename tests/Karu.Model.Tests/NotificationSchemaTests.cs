using Karu.Model.Diagnostics;
using Karu.Model.Schema;
using Karu.Model.Yaml;

namespace Karu.Model.Tests;

/// <summary>Schema part of add-notifications group 1: rule declarations in *.app.yaml and infra/notifications.yaml.</summary>
public class NotificationSchemaTests
{
    const string Rule = """
        notifications:
          ProductAwaitsApproval:
            renamedFrom: OldName
            trigger: { approval: ProductApproval, event: requested, step: ManagerReview }
            to: { approvers: true }
            message: { key: catalogue.notifications.productAwaitsApproval, text: 'Product {sku} ({name}) awaits your approval' }
        """;

    const string Binding = """
        channels:
          inApp: { adapter: InAppChannel }
          log: { adapter: LogChannel }
        defaults: { channels: [inApp, log] }
        """;

    static IReadOnlyList<Diagnostic> Check(string yaml, string schema, string path)
    {
        var diagnostics = new List<Diagnostic>();
        var file = YamlTreeLoader.LoadText(yaml, path, diagnostics);
        diagnostics.AddRange(new SchemaCheck().Validate(file, schema));
        return diagnostics;
    }

    static IReadOnlyList<Diagnostic> CheckRule(string yaml) => Check(yaml, SchemaCheck.App, "catalogue.app.yaml");
    static IReadOnlyList<Diagnostic> CheckBinding(string yaml) => Check(yaml, SchemaCheck.Notifications, "infra/notifications.yaml");

    [Fact]
    public void Sample_rule_loads_schema_part() => Assert.Empty(CheckRule(Rule));

    [Theory]
    [InlineData("to: { approvers: true }", "to: { role: Manager }")]
    [InlineData("to: { approvers: true }", "to: { requester: true }")]
    [InlineData("trigger: { approval: ProductApproval, event: requested, step: ManagerReview }", "trigger: { event: ProductRepriced }")]
    [InlineData("trigger: { approval: ProductApproval, event: requested, step: ManagerReview }", "trigger: { approval: Catalogue.ProductApproval, event: completed }")]
    // escalated is a schema-valid string; KARU818 checks that the approval has a step that escalates (add-jobs-and-escalation group 5)
    [InlineData("event: requested, step: ManagerReview", "event: escalated")]
    public void Valid_variants_pass(string from, string to)
    {
        Assert.Contains(from, Rule);
        Assert.Empty(CheckRule(Rule.Replace(from, to)));
    }

    [Fact]
    public void Channels_on_a_rule_is_an_unknown_key_listing_the_allowed_keys()
    {
        var yaml = Rule.Replace("renamedFrom: OldName", "channels: [log]");
        var d = Assert.Single(CheckRule(yaml));
        Assert.Equal(Codes.UnknownKey, d.Code);
        Assert.Equal((3, 5), (d.Line, d.Col));
        Assert.Contains("unknown key 'channels'", d.Message);
        Assert.EndsWith("Allowed keys: trigger, to, message, renamedFrom", d.Message);
    }

    [Theory]
    [InlineData("to: { role: Manager, requester: true }")]
    [InlineData("to: { approvers: true, requester: true }")]
    [InlineData("to: { role: Manager, approvers: true, requester: true }")]
    public void Two_recipients_are_a_positioned_error_at_to(string to)
    {
        var yaml = Rule.Replace("to: { approvers: true }", to);
        var d = Assert.Single(CheckRule(yaml));
        Assert.Equal(At(yaml, to[4..]), (d.Line, d.Col)); // the value of `to`
        Assert.Equal("catalogue.app.yaml", d.File);
        Assert.Contains("exactly one of role, approvers, requester", d.Message);
    }

    static (int Line, int Col) At(string text, string token)
    {
        var offset = text.IndexOf(token, StringComparison.Ordinal);
        Assert.True(offset >= 0, $"Token {token} not found");
        return (text[..offset].Count(c => c == '\n') + 1, offset - text.LastIndexOf('\n', offset));
    }

    // The error is placed at the first occurrence of `at` in the changed text.
    [Theory]
    [InlineData("to: { approvers: true }", "to: {}", "{}")]
    [InlineData("to: { approvers: true }", "to: { approvers: false }", "false")]
    [InlineData("to: { approvers: true }", "to: { requester: 1 }", "1 }")]
    [InlineData("to: { approvers: true }", "to: { role: manager }", "manager")]
    [InlineData("to: { approvers: true }", "to: { everyone: true }", "everyone")]
    [InlineData("key: catalogue.notifications.productAwaitsApproval", "key: Catalogue", "Catalogue")]
    [InlineData("key: catalogue.notifications.productAwaitsApproval", "key: catalogue", "catalogue,")]
    [InlineData("key: catalogue.notifications.productAwaitsApproval,", "key: catalogue.notifications.productAwaitsApproval, extra: 1,", "extra")]
    [InlineData("text: 'Product {sku} ({name}) awaits your approval'", "text: ''", "''")]
    [InlineData("step: ManagerReview", "step: managerReview", "managerReview")]
    [InlineData("approval: ProductApproval", "approval: productApproval", "productApproval")]
    [InlineData("approval: ProductApproval", "approval: Catalogue.Sub.ProductApproval", "Catalogue.Sub")]
    [InlineData("event: requested, ", "", "trigger:")] // trigger without event
    [InlineData("renamedFrom: OldName", "renamedFrom: oldName", "oldName")]
    [InlineData("event: requested", "event: requested, other: 1", "other")]
    public void Invalid_shapes_have_positioned_schema_errors(string from, string to, string at)
    {
        Assert.Contains(from, Rule);
        var yaml = Rule.Replace(from, to);
        var d = Assert.Single(CheckRule(yaml));
        Assert.Equal("catalogue.app.yaml", d.File);
        Assert.Equal(At(yaml, at), (d.Line, d.Col));
    }

    [Theory]
    [InlineData("to: { approvers: true }\n")]
    [InlineData("trigger: { approval: ProductApproval, event: requested, step: ManagerReview }\n")]
    [InlineData("message: { key: catalogue.notifications.productAwaitsApproval, text: 'Product {sku} ({name}) awaits your approval' }\n")]
    public void A_rule_needs_trigger_to_and_message(string line)
    {
        var yaml = Rule.Replace("    " + line.Trim() + "\n", "").Replace("    " + line.Trim(), "");
        Assert.DoesNotContain(line.Trim(), yaml);
        var d = Assert.Single(CheckRule(yaml));
        Assert.Equal(Codes.MissingRequired, d.Code);
    }

    [Fact]
    public void Sample_binding_loads_schema_part() => Assert.Empty(CheckBinding(Binding));

    [Fact]
    public void Settings_are_not_supported_yet_and_the_error_lists_adapter()
    {
        var yaml = "channels:\n  smtp: { adapter: SmtpChannel, settings: { host: smtp.local } }\ndefaults: { channels: [smtp] }\n";
        var d = Assert.Single(CheckBinding(yaml));
        Assert.Equal(Codes.UnknownKey, d.Code);
        Assert.Equal("infra/notifications.yaml", d.File);
        Assert.Equal((2, 33), (d.Line, d.Col));
        Assert.Contains("unknown key 'settings'", d.Message);
        Assert.EndsWith("Allowed keys: adapter", d.Message);
    }

    [Fact]
    public void Misspelt_key_default_lists_channels_and_defaults()
    {
        var yaml = "channels:\n  inApp: { adapter: InAppChannel }\ndefault: { channels: [inApp] }\n";
        var errors = CheckBinding(yaml);
        var d = Assert.Single(errors, x => x.Code == Codes.UnknownKey);
        Assert.Equal("infra/notifications.yaml", d.File);
        Assert.Equal((3, 1), (d.Line, d.Col));
        Assert.Contains("unknown key 'default'", d.Message);
        Assert.Contains("Allowed keys: channels, defaults", d.Message);
    }

    [Theory]
    [InlineData("defaults: { channels: [inApp, log] }", "defaults: { channels: [] }")]
    [InlineData("defaults: { channels: [inApp, log] }", "defaults: {}")]
    [InlineData("defaults: { channels: [inApp, log] }", "defaults: { channels: [inApp], extra: 1 }")]
    [InlineData("defaults: { channels: [inApp, log] }", "defaults: { channels: [InApp] }")]
    [InlineData("log: { adapter: LogChannel }", "log: {}")]
    [InlineData("log: { adapter: LogChannel }", "log: { adapter: logChannel }")]
    [InlineData("log: { adapter: LogChannel }", "Log: { adapter: LogChannel }")]
    public void Invalid_binding_shapes_have_positioned_schema_errors(string from, string to)
    {
        Assert.Contains(from, Binding);
        var errors = CheckBinding(Binding.Replace(from, to));
        Assert.NotEmpty(errors);
        Assert.All(errors, d => { Assert.True(d.Line > 0 && d.Col > 0); Assert.Equal("infra/notifications.yaml", d.File); });
    }

    [Theory]
    [InlineData("channels: { inApp: { adapter: InAppChannel } }\n")]
    [InlineData("defaults: { channels: [inApp] }\n")]
    public void Binding_needs_channels_and_defaults(string yaml) =>
        Assert.Single(CheckBinding(yaml), d => d.Code == Codes.MissingRequired);
}
