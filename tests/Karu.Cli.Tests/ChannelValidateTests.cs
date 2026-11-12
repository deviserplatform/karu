using Karu.Cli;

namespace Karu.Cli.Tests;

/// <summary><c>karu validate</c> with a channel binding (add-notifications design D9, task 5.3), on the <c>channels</c>
/// fixture of Karu.Extensions.Tests (its extension project is built through this project's ProjectReference).</summary>
[Collection(CliCollection.Name)]
public sealed class ChannelValidateTests : IDisposable
{
    readonly List<string> _temps = [];

    static string Channels()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "tests", "Karu.Extensions.Tests", "fixtures", "channels");
    }

    static (int Code, string Out, string Err) Run(params string[] args)
    {
        var o = new StringWriter(); var e = new StringWriter();
        var code = Program.Run(args, o, e);
        return (code, o.ToString(), e.ToString());
    }

    static string[] Lines(string text) => text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToArray();

    public void Dispose()
    {
        foreach (var t in _temps)
            try { Directory.Delete(t, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    /// <summary>A temp copy of the fixture (built output included) whose binding file is <paramref name="notifications"/>.</summary>
    string Variant(string notifications)
    {
        var to = Path.Combine(Path.GetTempPath(), "karu-chan-cli-" + Guid.NewGuid().ToString("N"));
        _temps.Add(to);
        CopyDir(Channels(), to);
        File.WriteAllText(Path.Combine(to, "infra", "notifications.yaml"), notifications);
        return to;
    }

    static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from))
        {
            var target = Path.Combine(to, Path.GetFileName(f));
            File.Copy(f, target);
            File.SetLastWriteTimeUtc(target, File.GetLastWriteTimeUtc(f));
        }
        foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }

    [Fact]
    public void A_fixture_adapter_validates()
    {
        var (code, stdout, stderr) = Run("validate", Channels());
        Assert.Equal(0, code);
        Assert.Equal(["model is valid"], Lines(stdout));
        Assert.Empty(stderr);
    }

    [Fact]
    public void Built_in_adapters_only_validate_without_extensions()
    {
        var model = Variant("channels:\n  inApp: { adapter: InAppChannel }\n  log: { adapter: LogChannel }\ndefaults: { channels: [inApp, log] }\n");
        Directory.Delete(Path.Combine(model, "extensions"), true);
        var (code, stdout, _) = Run("validate", model);
        Assert.Equal(0, code);
        Assert.Equal(["model is valid"], Lines(stdout));
    }

    [Fact]
    public void A_missing_adapter_fails_with_KARU928_at_the_adapter_in_the_binding_file()
    {
        var model = Variant("channels:\n  inApp:   { adapter: InAppChannel }\n  capture: { adapter: CapturingChannel }\n  email:   { adapter: SmtpChannel }\ndefaults: { channels: [inApp, capture] }\n");
        var (code, stdout, stderr) = Run("validate", model);
        Assert.Equal(1, code);
        Assert.Empty(stderr);
        Assert.Equal(
            ["infra/notifications.yaml:4:23: error KARU928: No class 'SmtpChannel' implementing INotificationChannel was found in the extension projects.",
             "1 error(s), 0 warning(s)"],
            Lines(stdout));
    }

    [Fact]
    public void An_abstract_adapter_fails_with_KARU928_and_no_KARU920()
    {
        var model = Variant("channels:\n  inApp: { adapter: InAppChannel }\n  slow:  { adapter: AbstractChannel }\ndefaults: { channels: [inApp] }\n");
        var (code, stdout, _) = Run("validate", model);
        Assert.Equal(1, code);
        var lines = Lines(stdout);
        Assert.Equal("infra/notifications.yaml:3:21: error KARU928: AbstractChannel must be a non-abstract class with a public parameterless constructor.", lines[0]);
        Assert.DoesNotContain(lines, l => l.Contains("KARU920"));
    }

    [Fact]
    public void A_reserved_name_class_fails_when_the_built_in_is_bound()
    {
        var model = Variant("channels:\n  inApp: { adapter: InAppChannel }\n  log:   { adapter: LogChannel }\ndefaults: { channels: [inApp, log] }\n");
        var (code, stdout, _) = Run("validate", model);
        Assert.Equal(1, code);
        Assert.Equal("infra/notifications.yaml:3:21: error KARU928: 'LogChannel' is a built-in adapter; rename the class.", Lines(stdout)[0]);
    }
}
