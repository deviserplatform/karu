using System.Net;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>Group 4 (add-backoffice-shell D7/D9, task 4.2): a selected theme is validated by the normal model load at startup (exit 2
/// through the existing model errors) and the manifest selection is fixed until the runtime restarts.</summary>
public sealed class ThemeStartupTests
{
    static RuntimeStartupException Refused(string css, string fixture = "catalogue-ui", bool createFile = true)
    {
        using var env = IdentityTestSupport.Env();
        var model = IdentityTestSupport.Model(fixture, m =>
        {
            File.AppendAllText(Path.Combine(m, "app.yaml"), "theme: brand\n");
            if (createFile)
            {
                Directory.CreateDirectory(Path.Combine(m, "themes", "brand"));
                File.WriteAllText(Path.Combine(m, "themes", "brand", "theme.css"), css);
            }
        });
        try
        {
            var ex = Assert.Throws<RuntimeStartupException>(() => ((IDisposable)RuntimeHost.Build(new RuntimeOptions(model),
                ["--environment", "Development", "--urls", "http://127.0.0.1:0"], b => b.ClearProviders())).Dispose());
            Assert.Equal(2, ex.ExitCode);
            Assert.Equal("model has errors; fix them (see `karu validate`) before starting the runtime", ex.Messages[^1]);
            foreach (var message in ex.Messages)
            {
                Assert.DoesNotContain(model, message);
                Assert.DoesNotContain(Path.GetDirectoryName(model)!, message);
                Assert.DoesNotContain("Exception", message);
            }
            return ex;
        }
        finally { try { Directory.Delete(Path.GetDirectoryName(model)!, true); } catch (IOException) { } }
    }

    [Theory]
    [InlineData("body {\n  color: red;\n}\n", "themes/brand/theme.css:1:1: error KARU608: theme CSS: selector is not allowed;")]
    [InlineData(":root {\n  --a: red;\n  color: red;\n}\n", "themes/brand/theme.css:3:3: error KARU608: theme CSS: property must be a custom property;")]
    [InlineData(":root {\n  --a: url(x);\n}\n", "themes/brand/theme.css:2:")]
    [InlineData(":root {\n  --a: red;\n", "KARU608: theme CSS: block is not closed;")]
    public void Initially_invalid_css_stops_startup_with_exit_2_and_the_positioned_diagnostic(string css, string expected)
    {
        var ex = Refused(css);
        Assert.Contains(ex.Messages, m => m.Contains(expected, StringComparison.Ordinal));
    }

    [Fact]
    public void A_missing_selected_file_stops_startup_with_exit_2_at_the_manifest_value()
    {
        var ex = Refused("", createFile: false);
        Assert.Contains(ex.Messages, m => m.Contains(":8: error KARU607: theme 'brand': cannot read themes/brand/theme.css (missing)", StringComparison.Ordinal) && m.StartsWith("app.yaml:"));
    }

    [Fact]
    public void An_oversized_selected_file_stops_startup_with_exit_2()
    {
        var ex = Refused(":root {\n  --a: 1;\n}\n" + new string('\n', Karu.Model.Themes.ThemeFiles.MaxBytes));
        Assert.Contains(ex.Messages, m => m.Contains("KARU607: theme 'brand': cannot read themes/brand/theme.css (unreadable)", StringComparison.Ordinal));
    }

    [Fact]
    public void The_theme_is_checked_for_dev_and_provider_models_too()
    {
        var dev = Refused("x {\n}\n", "catalogue-access");
        Assert.Contains(dev.Messages, m => m.Contains("KARU608"));
        using var env = IdentityTestSupport.Env(settings: true);
        var model = IdentityTestSupport.Model("oidc", m =>
        {
            File.AppendAllText(Path.Combine(m, "app.yaml"), "theme: brand\n");
        });
        try
        {
            var ex = Assert.Throws<RuntimeStartupException>(() => ((IDisposable)RuntimeHost.Build(new RuntimeOptions(model), ["--environment", "Development", "--urls", "http://127.0.0.1:0"], b => b.ClearProviders())).Dispose());
            Assert.Equal(2, ex.ExitCode);
            Assert.Contains(ex.Messages, m => m.Contains("KARU607") && m.Contains("(missing)"));
        }
        finally { try { Directory.Delete(Path.GetDirectoryName(model)!, true); } catch (IOException) { } }
    }

    [Fact]
    public async Task A_valid_theme_starts_cleanly_and_a_model_without_a_theme_logs_nothing_about_it()
    {
        await using var with = new ThemeRuntime("brand", ThemeRuntime.Good, "catalogue-ui");
        Assert.DoesNotContain(with.Logs.Messages, m => m.Contains("KARU607") || m.Contains("KARU608"));
        await using var without = new ThemeRuntime(null, null, "catalogue-ui");
        Assert.DoesNotContain(without.Logs.Messages, m => m.Contains("theme", StringComparison.OrdinalIgnoreCase) && !m.Contains("Karu runtime starting"));
        await ThemeRuntime.AssertServed(without, "");
    }

    [Fact]
    public async Task The_manifest_selection_is_fixed_until_restart_while_edits_of_the_selected_css_are_live()
    {
        await using var rt = new ThemeRuntime("brand", ThemeRuntime.Good, "catalogue-ui");
        rt.WriteCss(ThemeRuntime.Other, "second");
        var manifest = Path.Combine(rt.Model, "app.yaml");
        File.WriteAllText(manifest, File.ReadAllText(manifest).Replace("theme: brand", "theme: second"));
        await ThemeRuntime.AssertServed(rt, ThemeRuntime.Good); // the old selection stays
        rt.WriteCss(ThemeRuntime.Other + "\n");
        await ThemeRuntime.AssertServed(rt, ThemeRuntime.Other + "\n"); // brand's file is live-read, so the edit shows
        File.WriteAllText(manifest, File.ReadAllText(manifest).Replace("theme: second\n", ""));
        await ThemeRuntime.AssertServed(rt, ThemeRuntime.Other + "\n"); // removing the key changes nothing either

        // A restart over the same folder picks up the new manifest.
        await using var restarted = RuntimeHost.Build(new RuntimeOptions(rt.Model), ["--environment", "Development", "--urls", "http://127.0.0.1:0"], b => b.ClearProviders());
        await restarted.StartAsync();
        try
        {
            using var client = new HttpClient { BaseAddress = new Uri(restarted.Urls.Single()) };
            using var r = await client.GetAsync("/theme.css");
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            Assert.Equal("", await r.Content.ReadAsStringAsync());
        }
        finally { await restarted.StopAsync(); }
    }

    [Fact]
    public async Task A_theme_added_to_the_manifest_after_start_is_not_served_until_restart()
    {
        await using var rt = new ThemeRuntime(null, null, "catalogue-ui");
        File.AppendAllText(Path.Combine(rt.Model, "app.yaml"), "theme: brand\n");
        rt.WriteCss(ThemeRuntime.Good);
        await ThemeRuntime.AssertServed(rt, "");
    }
}
