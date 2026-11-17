using System.Net;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>Group 4 test support: a real Kestrel runtime over a fresh temporary model copy (own database, own theme files, own web
/// root), so that every test gets fresh rows and files and cleans them up. The requests pass through the actual middleware pipeline.</summary>
internal sealed class ThemeRuntime : IAsyncDisposable
{
    public const string Good = ":root {\n  --color-primary-600: #0b5cad;\n}\n";
    public const string Other = ":root {\n  --color-primary-600: #7a1fa2;\n}\n[data-theme=\"dark\"] {\n  --color-primary-600: #e0b3ff;\n}\n";
    public const string Bad = "body {\n  color: red;\n}\n";

    readonly IDisposable _env;
    readonly string _tmp;
    public WebApplication App { get; }
    public HttpClient Client { get; }
    public string Model { get; }
    public string? WebRoot { get; }
    public CapturingLoggerProvider Logs { get; } = new();

    /// <param name="theme">The slug selected in app.yaml (null: none).</param>
    /// <param name="css">Written to themes/&lt;theme&gt;/theme.css before start (null: no file).</param>
    /// <param name="webRootFiles">Creates a web root holding these files (name to text); null: no web root.</param>
    /// <param name="fixture">catalogue-ui has no roles (no access gate); catalogue-access has roles and the dev identity; oidc has a provider.</param>
    public ThemeRuntime(string? theme, string? css, string fixture = "catalogue-access", IReadOnlyDictionary<string, string>? webRootFiles = null,
        string environment = "Development")
    {
        _env = fixture == "oidc" ? IdentityTestSupport.Env(settings: true) : IdentityTestSupport.Env();
        Model = IdentityTestSupport.Model(fixture, m =>
        {
            if (theme is not null)
            {
                File.AppendAllText(Path.Combine(m, "app.yaml"), $"theme: {theme}\n");
                if (css is not null)
                {
                    Directory.CreateDirectory(Path.Combine(m, "themes", theme));
                    File.WriteAllText(Path.Combine(m, "themes", theme, "theme.css"), css);
                }
            }
        });
        _tmp = Path.GetDirectoryName(Model)!;
        if (webRootFiles is not null)
        {
            WebRoot = Path.Combine(_tmp, "web");
            Directory.CreateDirectory(WebRoot);
            foreach (var (name, text) in webRootFiles) File.WriteAllText(Path.Combine(WebRoot, name), text);
        }
        try
        {
            App = RuntimeHost.Build(new RuntimeOptions(Model, WebRoot: WebRoot),
                ["--environment", environment, "--urls", "http://127.0.0.1:0"], b => { b.ClearProviders(); b.AddProvider(Logs); });
            App.StartAsync().GetAwaiter().GetResult();
        }
        catch
        {
            _env.Dispose();
            throw;
        }
        Client = new HttpClient(new HttpClientHandler { UseCookies = true, AllowAutoRedirect = false }) { BaseAddress = new Uri(App.Urls.Single()) };
    }

    public string ThemeDir(string name = "brand") => Path.Combine(Model, "themes", name);
    public string CssPath(string name = "brand") => Path.Combine(ThemeDir(name), "theme.css");

    public void WriteCss(string css, string name = "brand")
    {
        Directory.CreateDirectory(ThemeDir(name));
        File.WriteAllText(CssPath(name), css);
    }

    public async Task<(HttpResponseMessage Response, string Body)> Get(string path, HttpClient? client = null)
    {
        var response = await (client ?? Client).GetAsync(path);
        return (response, await response.Content.ReadAsStringAsync());
    }

    /// <summary>The three D9 headers exactly (the value, not just a media-type match), on every outcome.</summary>
    public static void AssertHeaders(HttpResponseMessage r)
    {
        Assert.Equal("text/css; charset=utf-8", string.Join(",", r.Content.Headers.GetValues("Content-Type")));
        Assert.Equal("no-store", string.Join(",", r.Headers.GetValues("Cache-Control")));
        Assert.Equal("nosniff", string.Join(",", r.Headers.GetValues("X-Content-Type-Options")));
        var all = r.Headers.Concat(r.Content.Headers).Select(h => h.Key).ToList();
        Assert.DoesNotContain(all, n => n.Equals("ETag", StringComparison.OrdinalIgnoreCase) || n.Equals("Last-Modified", StringComparison.OrdinalIgnoreCase));
    }

    public static async Task AssertServed(ThemeRuntime rt, string expectedText, string path = "/theme.css", HttpClient? client = null)
    {
        var (r, body) = await rt.Get(path, client);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        AssertHeaders(r);
        Assert.Equal(expectedText, body);
    }

    public async Task AssertRefused(string expectedLogFragment, HttpClient? client = null)
    {
        var before = Logs.Messages.Count;
        var (r, body) = await Get("/theme.css", client);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        AssertHeaders(r);
        Assert.Equal("", body);
        Assert.Equal(0, r.Content.Headers.ContentLength);
        var logged = Logs.Messages.Skip(before).Where(m => m.Contains("theme.css refused")).ToList();
        Assert.NotEmpty(logged);
        Assert.Contains(logged, m => m.Contains(expectedLogFragment, StringComparison.Ordinal));
        foreach (var m in logged)
        {
            Assert.DoesNotContain(Model, m);
            Assert.DoesNotContain(_tmp, m);
            Assert.DoesNotContain("Exception", m);
            Assert.DoesNotContain("   at ", m);
        }
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        try { await App.StopAsync(); } catch (Exception) { /* already stopped */ }
        await App.DisposeAsync();
        _env.Dispose();
        try { Directory.Delete(_tmp, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

/// <summary>Group 4 (add-backoffice-shell D9, tasks 4.1 and 4.2): the real <c>GET /theme.css</c> pipeline over Kestrel.</summary>
public sealed class ThemeEndpointTests
{
    const string Index = "<!doctype html><html><body>SPA-INDEX</body></html>";
    const string Physical = "/* physical web-root theme */ body { color: red; }";

    static Dictionary<string, string> WebFiles() => new() { ["index.html"] = Index, ["theme.css"] = Physical, ["app.js"] = "console.log(1)" };

    static async Task AssertNoThemeLeak(ThemeRuntime rt, string body)
    {
        Assert.DoesNotContain("SPA-INDEX", body);
        Assert.DoesNotContain("physical web-root", body);
        await Task.CompletedTask;
    }

    // ----- 4.1: unconditional route, boundary, headers -----

    [Theory]
    [InlineData("catalogue-ui", false)]
    [InlineData("catalogue-ui", true)]
    [InlineData("catalogue-access", false)] // dev identity with roles: /api answers 401 signed out
    [InlineData("catalogue-access", true)]
    [InlineData("oidc", false)] // provider identity, signed out
    [InlineData("oidc", true)]
    public async Task No_selection_answers_200_empty_css_signed_out_with_and_without_a_web_root(string fixture, bool webRoot)
    {
        await using var rt = new ThemeRuntime(null, null, fixture, webRoot ? WebFiles() : null);
        if (fixture != "catalogue-ui")
            Assert.Equal(HttpStatusCode.Unauthorized, (await rt.Client.GetAsync("/api/metadata")).StatusCode); // the gate is on, the stylesheet is outside it
        await ThemeRuntime.AssertServed(rt, "");
        var (r, _) = await rt.Get("/theme.css");
        Assert.Equal(0, r.Content.Headers.ContentLength);
    }

    [Theory]
    [InlineData("catalogue-ui", false)]
    [InlineData("catalogue-ui", true)]
    [InlineData("catalogue-access", false)]
    [InlineData("catalogue-access", true)]
    [InlineData("oidc", false)]
    [InlineData("oidc", true)]
    public async Task A_selected_theme_is_served_signed_out_and_wins_over_a_web_root_file_and_the_spa_fallback(string fixture, bool webRoot)
    {
        await using var rt = new ThemeRuntime("brand", ThemeRuntime.Other, fixture, webRoot ? WebFiles() : null);
        await ThemeRuntime.AssertServed(rt, ThemeRuntime.Other);
        var (r, body) = await rt.Get("/theme.css");
        Assert.Equal(Encoding.UTF8.GetByteCount(ThemeRuntime.Other), r.Content.Headers.ContentLength);
        await AssertNoThemeLeak(rt, body);
    }

    [Fact]
    public async Task A_web_root_theme_css_and_index_never_win_without_a_selection()
    {
        await using var rt = new ThemeRuntime(null, null, "catalogue-ui", WebFiles());
        await ThemeRuntime.AssertServed(rt, "");
        // The rest of the web root is untouched: other static files and the SPA fallback still work.
        var (js, jsBody) = await rt.Get("/app.js");
        Assert.Equal(HttpStatusCode.OK, js.StatusCode);
        Assert.Equal("console.log(1)", jsBody);
        var (spa, spaBody) = await rt.Get("/catalogue/product");
        Assert.Equal(HttpStatusCode.OK, spa.StatusCode);
        Assert.Equal(Index, spaBody);
        var (root, rootBody) = await rt.Get("/");
        Assert.Equal(Index, rootBody);
    }

    [Fact]
    public async Task Without_a_web_root_other_paths_are_still_not_found_and_only_theme_css_is_special()
    {
        await using var rt = new ThemeRuntime("brand", ThemeRuntime.Good, "catalogue-ui");
        Assert.Equal(HttpStatusCode.NotFound, (await rt.Client.GetAsync("/other.css")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await rt.Client.GetAsync("/theme.css.map")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await rt.Client.GetAsync("/themes/brand/theme.css")).StatusCode); // the model folder is not a web root
        Assert.Equal(HttpStatusCode.NotFound, (await rt.Client.GetAsync("/sub/theme.css")).StatusCode);
    }

    [Fact]
    public async Task No_query_or_path_argument_selects_another_theme_and_conditional_requests_never_get_304()
    {
        await using var rt = new ThemeRuntime("brand", ThemeRuntime.Good, "catalogue-ui", WebFiles());
        rt.WriteCss(ThemeRuntime.Other, "other");
        foreach (var path in new[] { "/theme.css?theme=other", "/theme.css?name=other&file=../x", "/theme.css?", "/theme.css#other", "/theme.css?v=1" })
            await ThemeRuntime.AssertServed(rt, ThemeRuntime.Good, path);
        using var conditional = new HttpRequestMessage(HttpMethod.Get, "/theme.css");
        conditional.Headers.IfModifiedSince = DateTimeOffset.UtcNow.AddYears(1);
        conditional.Headers.TryAddWithoutValidation("If-None-Match", "*");
        using var response = await rt.Client.SendAsync(conditional);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(ThemeRuntime.Good, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task The_endpoint_does_not_change_metadata_session_or_notification_behaviour_signed_out_or_in()
    {
        await using var rt = new ThemeRuntime("zetashell", ThemeRuntime.Good, "catalogue-access", WebFiles());
        Assert.Equal(HttpStatusCode.Unauthorized, (await rt.Client.GetAsync("/api/metadata")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await rt.Client.GetAsync("/api/notifications")).StatusCode);
        await ThemeRuntime.AssertServed(rt, ThemeRuntime.Good);
        await TestSupport.SignIn(rt.Client);
        var (meta, body) = await rt.Get("/api/metadata");
        Assert.Equal(HttpStatusCode.OK, meta.StatusCode);
        Assert.DoesNotContain("zetashell", body); // no theme name in role metadata
        Assert.DoesNotContain("theme", body, StringComparison.OrdinalIgnoreCase);
        Assert.True(meta.Headers.Contains("X-Karu-Model-Commit"));
        using var theme = await rt.Client.GetAsync("/theme.css");
        Assert.False(theme.Headers.Contains("X-Karu-Model-Commit")); // outside the /api commit header
        Assert.Equal(HttpStatusCode.OK, (await rt.Client.GetAsync("/api/session")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await rt.Client.GetAsync("/api/notifications")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await rt.Client.GetAsync("/api/data/catalogue/Product")).StatusCode);
    }

    // ----- 4.2: reread and validate every request -----

    [Fact]
    public async Task A_valid_edit_is_served_by_the_same_instance_and_line_endings_are_kept_and_one_bom_removed()
    {
        await using var rt = new ThemeRuntime("brand", ThemeRuntime.Good, "catalogue-ui", WebFiles());
        await ThemeRuntime.AssertServed(rt, ThemeRuntime.Good);
        rt.WriteCss(ThemeRuntime.Other);
        await ThemeRuntime.AssertServed(rt, ThemeRuntime.Other);
        var crlf = ":root {\r\n  --color-primary-600: #123456;\r\n}\r\n";
        rt.WriteCss(crlf);
        await ThemeRuntime.AssertServed(rt, crlf);
        File.WriteAllBytes(rt.CssPath(), [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(ThemeRuntime.Good)]);
        var (r, bytes) = (await rt.Client.GetAsync("/theme.css"), Array.Empty<byte>());
        Assert.Equal(Encoding.UTF8.GetBytes(ThemeRuntime.Good), await r.Content.ReadAsByteArrayAsync()); // no BOM on the wire
        rt.WriteCss("");
        await ThemeRuntime.AssertServed(rt, "");
        rt.WriteCss(ThemeRuntime.Good);
        await ThemeRuntime.AssertServed(rt, ThemeRuntime.Good);
    }

    [Fact]
    public async Task The_cap_is_inclusive_and_one_more_byte_is_refused_then_a_valid_file_recovers()
    {
        await using var rt = new ThemeRuntime("brand", ThemeRuntime.Good, "catalogue-ui");
        var pad = ThemeFilesCap() - Encoding.UTF8.GetByteCount(ThemeRuntime.Good);
        var atCap = ThemeRuntime.Good + new string('\n', pad);
        rt.WriteCss(atCap);
        Assert.Equal(ThemeFilesCap(), new FileInfo(rt.CssPath()).Length);
        await ThemeRuntime.AssertServed(rt, atCap);
        rt.WriteCss(atCap + "\n");
        await rt.AssertRefused("(unreadable)");
        rt.WriteCss(ThemeRuntime.Good);
        await ThemeRuntime.AssertServed(rt, ThemeRuntime.Good);
    }

    static int ThemeFilesCap() => Karu.Model.Themes.ThemeFiles.MaxBytes;

    static string ManifestPosition(ThemeRuntime rt)
    {
        var lines = File.ReadAllLines(Path.Combine(rt.Model, "app.yaml"));
        var line = Array.FindIndex(lines, l => l.StartsWith("theme: ", StringComparison.Ordinal)) + 1;
        Assert.True(line > 0);
        return $"app.yaml:{line}:8: error KARU607: theme 'brand': cannot read themes/brand/theme.css";
    }

    [Fact]
    public async Task A_deleted_or_missing_file_or_folder_answers_422_with_a_safe_positioned_log_and_no_stale_bytes()
    {
        await using var rt = new ThemeRuntime("brand", ThemeRuntime.Good, "catalogue-ui", WebFiles());
        await ThemeRuntime.AssertServed(rt, ThemeRuntime.Good);
        File.Delete(rt.CssPath());
        await rt.AssertRefused(ManifestPosition(rt) + " (missing)");
        await rt.AssertRefused(ManifestPosition(rt) + " (missing)"); // again: still refused, nothing cached
        Directory.Delete(rt.ThemeDir());
        await rt.AssertRefused(ManifestPosition(rt) + " (missing)");
        Directory.Delete(Path.Combine(rt.Model, "themes"));
        await rt.AssertRefused(ManifestPosition(rt) + " (missing)");
        rt.WriteCss(ThemeRuntime.Other);
        await ThemeRuntime.AssertServed(rt, ThemeRuntime.Other);
    }

    [Theory]
    [InlineData("body {\n  color: red;\n}\n", "themes/brand/theme.css:1:1: error KARU608: theme CSS: selector is not allowed;")]
    [InlineData(":root {\n  color: red;\n}\n", "themes/brand/theme.css:2:3: error KARU608: theme CSS: property must be a custom property;")]
    [InlineData(":root {\n  --a: url(http://x.test/a.png);\n}\n", "themes/brand/theme.css:2:")]
    [InlineData(":root {\n  --a: red !important;\n}\n", "themes/brand/theme.css:2:")]
    [InlineData(":root {\n  --a: red;\n", "KARU608: theme CSS: block is not closed;")]
    [InlineData("@import 'x.css';\n", "themes/brand/theme.css:1:1: error KARU608")]
    public async Task Invalid_css_after_startup_answers_422_never_the_invalid_or_the_previous_bytes(string invalid, string logFragment)
    {
        await using var rt = new ThemeRuntime("brand", ThemeRuntime.Good, "catalogue-ui", WebFiles());
        await ThemeRuntime.AssertServed(rt, ThemeRuntime.Good);
        rt.WriteCss(invalid);
        await rt.AssertRefused(logFragment);
        var (r, body) = await rt.Get("/theme.css");
        Assert.Equal("", body);
        rt.WriteCss(ThemeRuntime.Other);
        await ThemeRuntime.AssertServed(rt, ThemeRuntime.Other);
    }

    [Fact]
    public async Task Invalid_utf8_and_a_second_bom_are_refused_on_a_running_instance()
    {
        await using var rt = new ThemeRuntime("brand", ThemeRuntime.Good, "catalogue-ui");
        File.WriteAllBytes(rt.CssPath(), [.. Encoding.UTF8.GetBytes(":root {\n  --a: "), 0xFF, 0xFE, .. Encoding.UTF8.GetBytes(";\n}\n")]);
        await rt.AssertRefused(ManifestPosition(rt) + " (unreadable)");
        File.WriteAllBytes(rt.CssPath(), [0xEF, 0xBB, 0xBF, 0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(ThemeRuntime.Good)]);
        var (r, body) = await rt.Get("/theme.css");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.Equal("", body);
        rt.WriteCss(ThemeRuntime.Good);
        await ThemeRuntime.AssertServed(rt, ThemeRuntime.Good);
    }

    [Fact]
    public async Task Linked_replacements_are_refused_not_followed_and_the_target_is_never_served()
    {
        if (OperatingSystem.IsWindows()) return; // links need privileges there; the reader tests cover the portable cases
        await using var rt = new ThemeRuntime("brand", ThemeRuntime.Good, "catalogue-ui", WebFiles());
        var outside = Path.Combine(Path.GetDirectoryName(rt.Model)!, "outside");
        Directory.CreateDirectory(outside);
        const string Secret = ":root {\n  --secret: 1;\n}\n";
        File.WriteAllText(Path.Combine(outside, "theme.css"), Secret);
        File.WriteAllText(Path.Combine(rt.Model, "inside.css"), Secret);

        // File link, to a file outside the model.
        File.Delete(rt.CssPath());
        File.CreateSymbolicLink(rt.CssPath(), Path.Combine(outside, "theme.css"));
        await rt.AssertRefused(ManifestPosition(rt) + " (symbolic links are not allowed)");
        // File link, to a valid file inside the model: links are refused even when internal.
        File.Delete(rt.CssPath());
        File.CreateSymbolicLink(rt.CssPath(), Path.Combine(rt.Model, "inside.css"));
        await rt.AssertRefused(ManifestPosition(rt) + " (symbolic links are not allowed)");
        File.Delete(rt.CssPath());
        // Directory link: themes/brand -> outside.
        Directory.Delete(rt.ThemeDir());
        Directory.CreateSymbolicLink(rt.ThemeDir(), outside);
        await rt.AssertRefused(ManifestPosition(rt) + " (symbolic links are not allowed)");
        Directory.Delete(rt.ThemeDir()); // removes only the link
        Assert.True(File.Exists(Path.Combine(outside, "theme.css")));
        // The whole themes folder linked.
        Directory.Delete(Path.Combine(rt.Model, "themes"));
        var real = Path.Combine(Path.GetDirectoryName(rt.Model)!, "real-themes");
        Directory.CreateDirectory(Path.Combine(real, "brand"));
        File.WriteAllText(Path.Combine(real, "brand", "theme.css"), ThemeRuntime.Good);
        Directory.CreateSymbolicLink(Path.Combine(rt.Model, "themes"), real);
        await rt.AssertRefused(ManifestPosition(rt) + " (symbolic links are not allowed)");
        Directory.Delete(Path.Combine(rt.Model, "themes"));
        // A regular file again recovers.
        rt.WriteCss(ThemeRuntime.Other);
        await ThemeRuntime.AssertServed(rt, ThemeRuntime.Other);
    }

    [Fact]
    public async Task A_directory_or_an_unreadable_file_in_place_of_the_stylesheet_is_refused_then_recovers()
    {
        await using var rt = new ThemeRuntime("brand", ThemeRuntime.Good, "catalogue-ui");
        File.Delete(rt.CssPath());
        Directory.CreateDirectory(rt.CssPath());
        await rt.AssertRefused(ManifestPosition(rt) + " (unreadable)");
        Directory.Delete(rt.CssPath());
        rt.WriteCss(ThemeRuntime.Good);
        await ThemeRuntime.AssertServed(rt, ThemeRuntime.Good);

        if (OperatingSystem.IsWindows()) return;
        File.SetUnixFileMode(rt.CssPath(), UnixFileMode.None);
        try
        {
            if (CanReadDespiteMode(rt.CssPath())) return; // running as a privileged user: the mode is not a barrier here
            await rt.AssertRefused(ManifestPosition(rt) + " (unreadable)");
        }
        finally { File.SetUnixFileMode(rt.CssPath(), UnixFileMode.UserRead | UnixFileMode.UserWrite); }
        await ThemeRuntime.AssertServed(rt, ThemeRuntime.Good);
    }

    static bool CanReadDespiteMode(string path)
    {
        try { using var s = File.OpenRead(path); return true; }
        catch (UnauthorizedAccessException) { return false; }
    }

    [System.Runtime.InteropServices.DllImport("libc", EntryPoint = "mkfifo", SetLastError = true)]
    static extern int Mkfifo([System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.LPUTF8Str)] string path, uint mode);

    [Fact]
    public async Task A_FIFO_replacement_is_refused_within_five_seconds_without_a_blocked_request_and_a_regular_file_recovers()
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS()) return; // FIFOs are a Unix file type
        await using var rt = new ThemeRuntime("brand", ThemeRuntime.Good, "catalogue-ui");
        await ThemeRuntime.AssertServed(rt, ThemeRuntime.Good);
        File.Delete(rt.CssPath());
        Assert.True(Mkfifo(rt.CssPath(), 0x180) == 0, "mkfifo failed");
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var before = rt.Logs.Messages.Count;
            Task<HttpResponseMessage> request = rt.Client.GetAsync("/theme.css", cts.Token);
            try
            {
                using var response = await request;
                Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
                ThemeRuntime.AssertHeaders(response);
                Assert.Equal("", await response.Content.ReadAsStringAsync());
            }
            catch (OperationCanceledException)
            {
                // A regression would block in open/read: release the server thread by opening both FIFO ends, then fail.
                try { using var release = new FileStream(rt.CssPath(), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                Assert.Fail("GET /theme.css blocked on a FIFO");
            }
            Assert.Contains(rt.Logs.Messages.Skip(before), m => m.Contains(ManifestPosition(rt) + " (unreadable)"));
        }
        finally { File.Delete(rt.CssPath()); }
        rt.WriteCss(ThemeRuntime.Other);
        await ThemeRuntime.AssertServed(rt, ThemeRuntime.Other);
    }

    [Fact]
    public async Task Ordinary_signed_in_requests_stay_healthy_while_the_theme_is_refused_and_after_recovery()
    {
        await using var rt = new ThemeRuntime("brand", ThemeRuntime.Good, "catalogue-access", WebFiles());
        await TestSupport.SignIn(rt.Client);
        rt.WriteCss(Bad());
        for (var i = 0; i < 2; i++)
        {
            await rt.AssertRefused("KARU608");
            Assert.Equal(HttpStatusCode.OK, (await rt.Client.GetAsync("/api/metadata")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await rt.Client.GetAsync("/api/session")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await rt.Client.GetAsync("/api/data/catalogue/Product")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await rt.Client.GetAsync("/api/notifications")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await rt.Client.GetAsync("/api/notifications/unread")).StatusCode);
        }
        File.Delete(rt.CssPath());
        await rt.AssertRefused("KARU607");
        Assert.Equal(HttpStatusCode.OK, (await rt.Client.GetAsync("/api/metadata")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await rt.Client.GetAsync("/api/data/catalogue/Product")).StatusCode);
        var (spa, body) = await rt.Get("/catalogue/product");
        Assert.Equal(HttpStatusCode.OK, spa.StatusCode);
        Assert.Contains("SPA-INDEX", body);
        rt.WriteCss(ThemeRuntime.Good);
        await ThemeRuntime.AssertServed(rt, ThemeRuntime.Good);
    }

    static string Bad() => ThemeRuntime.Bad;

    [Fact]
    public async Task Concurrent_requests_each_validate_and_none_sees_a_mixture()
    {
        await using var rt = new ThemeRuntime("brand", ThemeRuntime.Good, "catalogue-ui");
        var results = await Task.WhenAll(Enumerable.Range(0, 40).Select(async _ =>
        {
            var (r, body) = await rt.Get("/theme.css");
            return (r.StatusCode, body);
        }));
        Assert.All(results, x => { Assert.Equal(HttpStatusCode.OK, x.StatusCode); Assert.Equal(ThemeRuntime.Good, x.body); });
    }

    // ----- 4.3: proxy and documentation -----

    [Fact]
    public void The_dev_proxy_parses_and_sends_theme_css_to_the_same_runtime_target_as_api()
    {
        var proxy = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(TestSupport.RepoRoot, "web", "proxy.conf.json")))!.AsObject();
        var theme = Assert.Single(proxy, p => p.Key != "/api");
        // Vite treats a plain key as a prefix, and a key starting with ^ as a regex against the URL (including query).
        Assert.StartsWith("^", theme.Key);
        var matcher = new System.Text.RegularExpressions.Regex(theme.Key);
        foreach (var url in new[] { "/theme.css", "/theme.css?reload=1", "/theme.css?theme=other&v=2" })
            Assert.True(matcher.IsMatch(url), url);
        foreach (var url in new[] { "/theme.css.map", "/theme.css/child", "/theme.css-extra", "/themeXcss", "/other/theme.css" })
            Assert.False(matcher.IsMatch(url), url);
        Assert.Equal((string?)proxy["/api"]!["target"], (string?)theme.Value!["target"]);
        Assert.Equal(proxy["/api"]!.ToJsonString(), theme.Value!.ToJsonString());
        Assert.False(File.Exists(Path.Combine(TestSupport.RepoRoot, "web", "public", "theme.css")), "no placeholder");
        Assert.False(File.Exists(Path.Combine(TestSupport.RepoRoot, "web", "src", "theme.css")), "no placeholder");
    }

    static string Documented(string kind)
    {
        var readme = File.ReadAllText(Path.Combine(TestSupport.RepoRoot, "src", "Karu.Runtime", "README.md")).Replace("\r\n", "\n");
        var open = "```css " + kind + "\n";
        var from = readme.IndexOf(open, StringComparison.Ordinal);
        Assert.True(from >= 0, kind);
        from += open.Length;
        return readme[from..readme.IndexOf("```", from, StringComparison.Ordinal)];
    }

    [Fact]
    public async Task The_documented_valid_and_invalid_examples_behave_as_documented_through_the_shared_reader_and_the_endpoint()
    {
        var valid = Documented("theme-valid");
        var invalid = Documented("theme-invalid");
        Assert.Empty(Karu.Model.Themes.ThemeCss.Validate("themes/brand/theme.css", valid));
        var errors = Karu.Model.Themes.ThemeCss.Validate("themes/brand/theme.css", invalid);
        var error = Assert.Single(errors);
        Assert.Equal(("themes/brand/theme.css", 2), (error.File, error.Line));
        Assert.Contains("property must be a custom property", error.Message);

        await using var rt = new ThemeRuntime("brand", valid, "catalogue-ui");
        await ThemeRuntime.AssertServed(rt, valid);
        rt.WriteCss(invalid);
        await rt.AssertRefused("themes/brand/theme.css:2:");
    }
}
