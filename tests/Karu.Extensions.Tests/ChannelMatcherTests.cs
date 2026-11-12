using Karu.Extensions.Sdk;
using Karu.Metamodel.Infra;
using Karu.Model;
using Karu.Model.Diagnostics;
using Karu.Model.Extensions;

namespace Karu.Extensions.Tests;

/// <summary>Binding adapters to classes of the <c>channels</c> fixture, through the matcher and the loader (design D9,
/// task 5.3). Only KARU928 and KARU920 are compared, so model rules of other groups do not matter.</summary>
public sealed class ChannelMatcherTests : IDisposable
{
    static string Channels => Path.Combine(Fixture.Root, "channels");
    const string Project = "Channels.Extensions";
    readonly Fixture _fixture = new();

    public void Dispose() => _fixture.Dispose();

    static NotificationBindingDef Binding(params (string Name, string Adapter)[] channels) =>
        new(channels.Select(c => new ChannelBindingDef(c.Name, c.Adapter)).ToArray(), ["inApp"]);

    static ExtensionAssembly Assembly() => ExtensionAssemblyLoader.Load(Fixture.DebugDll(Channels, Project));

    static ExtensionLoadResult Load(string folder)
    {
        var loaded = ModelLoader.Load(folder);
        Assert.False(loaded.HasErrors, string.Join("\n", loaded.Diagnostics));
        var built = MetamodelBuilder.Build(loaded);
        return ExtensionLoader.Load(loaded, built.Model!, built.Notifications);
    }

    /// <summary>A temp copy of the fixture whose binding names <paramref name="extraChannels"/> besides inApp and capture.</summary>
    string Variant(string channelsYaml)
    {
        var copy = _fixture.Copy(Channels);
        File.WriteAllText(Path.Combine(copy, "infra", "notifications.yaml"),
            $"channels:\n  inApp:   {{ adapter: InAppChannel }}\n  capture: {{ adapter: CapturingChannel }}\n{channelsYaml}defaults: {{ channels: [inApp, capture] }}\n");
        return copy;
    }

    static List<Diagnostic> Relevant(ExtensionLoadResult r) =>
        r.Diagnostics.Where(d => d.Code is Codes.ChannelAdapter or Codes.UnusableImplementation).ToList();

    [Fact]
    public void The_fixture_adapter_is_bound_by_channel_name_and_built_ins_are_not_listed()
    {
        var result = Load(Channels);
        Assert.Empty(result.Diagnostics);
        Assert.False(result.HasErrors);
        var bound = Assert.Single(result.Channels);
        Assert.Equal("capture", bound.Key);
        Assert.Equal("Channels.Extensions.CapturingChannel", bound.Value.GetType().FullName);
        Assert.NotNull(result.Invoker);
    }

    [Fact]
    public async Task The_bound_adapter_delivers_through_the_invoker()
    {
        var channel = Load(Channels).Channels["capture"];
        var message = new ChannelMessage("capture", 1, "Catalogue.X", new ChannelRecipient("dev:a", "a", "a@example.test"), "s", "b", "k", null);
        Assert.True((await ChannelInvoker.SendAsync(channel, message, TimeSpan.FromSeconds(30))).IsSent);
        var failed = await ChannelInvoker.SendAsync(channel, message with { Body = "fail:Unavailable" }, TimeSpan.FromSeconds(30));
        Assert.Equal("Unavailable", failed.Error);
        var thrown = await ChannelInvoker.SendAsync(channel, message with { Body = "throw" }, TimeSpan.FromSeconds(30));
        Assert.Equal("InvalidOperationException: capture refused", thrown.Error);
        var received = (IReadOnlyList<ChannelMessage>)channel.GetType().GetProperty("Received")!.GetValue(null)!;
        Assert.Contains(received, m => m == message);
    }

    [Fact]
    public void The_fixture_adapter_classes_raise_no_KARU920_and_no_other_extension_diagnostic()
    {
        var result = Load(Channels);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == Codes.UnusableImplementation);
        Assert.Empty(result.Diagnostics);
    }

    [Fact]
    public void Built_ins_need_no_assembly()
    {
        var match = ChannelMatcher.Match(Binding(("inApp", "InAppChannel"), ("log", "LogChannel")), []);
        Assert.Empty(match.Problems);
        Assert.Empty(match.Bound);

        var none = ChannelMatcher.Match(NotificationBindingDef.Default, []);
        Assert.Empty(none.Problems);
        Assert.Empty(none.Bound);
    }

    [Fact]
    public void A_model_without_extensions_and_with_built_ins_only_loads()
    {
        var copy = _fixture.Copy(Channels, withBuild: false);
        Directory.Delete(Path.Combine(copy, "extensions"), true);
        File.WriteAllText(Path.Combine(copy, "infra", "notifications.yaml"),
            "channels:\n  inApp: { adapter: InAppChannel }\n  log: { adapter: LogChannel }\ndefaults: { channels: [inApp, log] }\n");
        var result = Load(copy);
        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.Projects);
        Assert.Empty(result.Channels);
    }

    [Fact]
    public void A_model_without_a_binding_file_uses_the_default_binding()
    {
        var copy = _fixture.Copy(Channels);
        File.Delete(Path.Combine(copy, "infra", "notifications.yaml"));
        var result = Load(copy);
        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.Channels);
    }

    [Fact]
    public void A_missing_adapter_is_KARU928_at_the_adapter_value()
    {
        var copy = Variant("  email:   { adapter: SmtpChannel }\n");
        var result = Load(copy);
        var d = Assert.Single(Relevant(result));
        Assert.Equal(Codes.ChannelAdapter, d.Code);
        Assert.Equal(Severity.Error, d.Severity);
        Assert.Equal("infra/notifications.yaml", d.File);
        Assert.Equal((4, 23), (d.Line, d.Col));
        Assert.Equal("No class 'SmtpChannel' implementing INotificationChannel was found in the extension projects.", d.Message);
        Assert.True(result.HasErrors);
        Assert.Null(result.Invoker);
        Assert.Empty(result.Channels);
    }

    [Fact]
    public void A_missing_adapter_in_a_model_without_projects_says_so()
    {
        var copy = Variant("  email:   { adapter: SmtpChannel }\n");
        Directory.Delete(Path.Combine(copy, "extensions"), true);
        File.WriteAllText(Path.Combine(copy, "infra", "notifications.yaml"),
            "channels:\n  inApp: { adapter: InAppChannel }\n  email: { adapter: SmtpChannel }\ndefaults: { channels: [inApp] }\n");
        var d = Assert.Single(Relevant(Load(copy)));
        Assert.Equal((3, 21), (d.Line, d.Col));
        Assert.Equal("No class 'SmtpChannel' implementing INotificationChannel was found in the extension projects.", d.Message);
    }

    [Fact]
    public void A_class_that_does_not_implement_the_contract_does_not_count()
    {
        var d = Assert.Single(Relevant(Load(Variant("  plain:   { adapter: PlainChannel }\n"))));
        Assert.Equal(Codes.ChannelAdapter, d.Code);
        Assert.Equal("No class 'PlainChannel' implementing INotificationChannel was found in the extension projects.", d.Message);
    }

    [Fact]
    public void A_missing_adapter_close_to_a_class_suggests_it()
    {
        var d = Assert.Single(Relevant(Load(Variant("  other:   { adapter: CapturingChanel }\n"))));
        Assert.Equal(Codes.ChannelAdapter, d.Code);
        Assert.Equal("No class 'CapturingChanel' implementing INotificationChannel was found in the extension projects (did you mean 'CapturingChannel'?).", d.Message);
    }

    [Theory]
    [InlineData("TwinChannel", "'TwinChannel' is found in Channels.Extensions.First.TwinChannel and Channels.Extensions.Second.TwinChannel; rename one.")]
    [InlineData("AbstractChannel", "AbstractChannel must be a non-abstract class with a public parameterless constructor.")]
    [InlineData("NeedsArgumentChannel", "NeedsArgumentChannel must be a non-abstract class with a public parameterless constructor.")]
    [InlineData("HiddenChannel", "HiddenChannel must be a non-abstract class with a public parameterless constructor.")]
    [InlineData("ThrowingConstructorChannel", "ThrowingConstructorChannel could not be created: no config")]
    public void An_unusable_adapter_is_KARU928_at_the_adapter_value(string adapter, string message)
    {
        var result = Load(Variant($"  other:   {{ adapter: {adapter} }}\n"));
        var d = Assert.Single(Relevant(result));
        Assert.Equal(Codes.ChannelAdapter, d.Code);
        Assert.Equal("infra/notifications.yaml", d.File);
        Assert.Equal((4, 23), (d.Line, d.Col));
        Assert.Equal(message, d.Message);
        Assert.Empty(result.Channels);
    }

    [Fact]
    public void A_class_reusing_a_built_in_name_is_KARU928_when_the_name_is_bound()
    {
        var result = Load(Variant("  log:     { adapter: LogChannel }\n"));
        var d = Assert.Single(Relevant(result));
        Assert.Equal(Codes.ChannelAdapter, d.Code);
        Assert.Equal((4, 23), (d.Line, d.Col));
        Assert.Equal("'LogChannel' is a built-in adapter; rename the class.", d.Message);
    }

    [Fact]
    public void Every_bad_channel_is_reported_in_file_order_and_the_good_ones_still_match()
    {
        var match = ChannelMatcher.Match(
            Binding(("inApp", "InAppChannel"), ("capture", "CapturingChannel"), ("a", "AbstractChannel"), ("b", "SmtpChannel"), ("c", "CapturingChannel")),
            [Assembly()]);
        Assert.Equal(["a", "b"], match.Problems.Select(p => p.Channel));
        Assert.Equal([ChannelProblemKind.Abstract, ChannelProblemKind.Missing], match.Problems.Select(p => p.Kind));
        Assert.Equal(["capture", "c"], match.Bound.Keys.OrderBy(k => k == "capture" ? 0 : 1));
        Assert.Same(match.Bound["capture"], match.Bound["c"]);
    }

    [Fact]
    public void An_adapter_that_may_live_in_an_unbuilt_project_is_not_reported_missing()
    {
        var match = ChannelMatcher.Match(Binding(("email", "SmtpChannel")), [], requireAll: false);
        Assert.Empty(match.Problems);
        Assert.Empty(match.Bound);
    }

    [Fact]
    public void The_match_problem_kinds_are_named_in_the_result()
    {
        var match = ChannelMatcher.Match(
            Binding(("t", "TwinChannel"), ("n", "NeedsArgumentChannel"), ("h", "HiddenChannel"), ("l", "LogChannel")), [Assembly()]);
        Assert.Equal([ChannelProblemKind.Ambiguous, ChannelProblemKind.NoParameterlessConstructor, ChannelProblemKind.NotPublic, ChannelProblemKind.ReservedName],
            match.Problems.Select(p => p.Kind));
    }

    [Fact]
    public void ContractMatching_does_not_treat_adapter_classes_as_contract_candidates()
    {
        var (_, model) = Fixture.Build(Channels);
        var match = ContractMatcher.Match(model, [Assembly()]);
        Assert.Empty(match.Problems);
        Assert.Empty(match.Bound);
    }
}
