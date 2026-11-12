using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>KARU707 on infra/notifications.yaml (add-notifications design D4, notification-channels "Binding checked at load").</summary>
public class NotificationBindingRuleTests
{
    const string Binding = NotificationFixture.Binding;

    [Fact]
    public void Default_naming_an_unbound_channel_names_the_declared_channels()
    {
        using var f = new NotificationFixture();
        f.Edit(Binding, "[inApp, log]", "[inApp, email]");
        Assert.Equal("Default channel 'email' is not declared; declared channels: inApp, log.",
            f.Single(Codes.NotificationBinding, Binding, "email").Message);
    }

    [Fact]
    public void In_app_missing_from_the_defaults_is_reported_at_the_defaults_channels()
    {
        using var f = new NotificationFixture();
        f.Edit(Binding, "[inApp, log]", "[log]");
        Assert.Equal("The in-app channel 'inApp' must be a default channel.",
            f.Single(Codes.NotificationBinding, Binding, "channels", 2).Message);
    }

    [Fact]
    public void A_repeated_default_is_reported_at_the_second_use()
    {
        using var f = new NotificationFixture();
        f.Edit(Binding, "[inApp, log]", "[inApp, log, log]");
        Assert.Equal("Default channel 'log' is listed twice.", f.Single(Codes.NotificationBinding, Binding, ", log]", 1, 2).Message);
    }

    [Fact]
    public void No_channel_with_InAppChannel_is_reported_at_channels()
    {
        using var f = new NotificationFixture();
        f.Edit(Binding, "inApp: { adapter: InAppChannel }", "inApp: { adapter: SmtpChannel }");
        Assert.Equal("No channel uses InAppChannel; declare inApp: { adapter: InAppChannel }.",
            f.Single(Codes.NotificationBinding, Binding, "channels").Message);
    }

    [Fact]
    public void Two_InAppChannel_channels_are_reported_at_the_second()
    {
        using var f = new NotificationFixture();
        f.Edit(Binding, "  log: { adapter: LogChannel }\n", "  log: { adapter: LogChannel }\n  bell: { adapter: InAppChannel }\n");
        Assert.Equal("Only one channel may use InAppChannel; 'bell' and 'inApp' both do.",
            f.Single(Codes.NotificationBinding, Binding, "bell").Message);
    }

    [Fact]
    public void Three_InAppChannel_channels_are_listed()
    {
        using var f = new NotificationFixture();
        f.Edit(Binding, "  log: { adapter: LogChannel }\n",
            "  log: { adapter: LogChannel }\n  bell: { adapter: InAppChannel }\n  alert: { adapter: InAppChannel }\n");
        Assert.Equal("Only one channel may use InAppChannel; 'alert', 'bell' and 'inApp' all do.",
            f.Single(Codes.NotificationBinding, Binding, "bell").Message);
    }

    [Fact]
    public void The_in_app_channel_may_have_any_name()
    {
        using var f = new NotificationFixture();
        f.Edit(Binding, "inApp: { adapter: InAppChannel }", "bell: { adapter: InAppChannel }").Edit(Binding, "[inApp, log]", "[log]");
        Assert.Equal("The in-app channel 'bell' must be a default channel.",
            f.Single(Codes.NotificationBinding, Binding, "channels", 2).Message);
    }

    [Fact]
    public void A_binding_with_schema_errors_is_not_checked_further()
    {
        using var f = new NotificationFixture();
        f.Edit(Binding, "defaults:", "default:");
        var errors = f.Load().Diagnostics.Where(d => d.File == Binding).ToList();
        Assert.NotEmpty(errors);
        Assert.DoesNotContain(errors, d => d.Code == Codes.NotificationBinding);
    }

    [Fact]
    public void Without_the_file_nothing_is_checked()
    {
        using var f = new NotificationFixture("notifications-nobinding");
        Assert.Empty(f.Load().Diagnostics);
    }

    [Fact]
    public void The_sample_binding_loads_clean()
    {
        using var f = new NotificationFixture();
        Assert.Empty(f.Load().Diagnostics);
    }
}
