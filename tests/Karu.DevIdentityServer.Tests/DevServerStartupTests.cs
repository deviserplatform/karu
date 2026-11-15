namespace Karu.DevIdentityServer.Tests;

/// <summary>Host and options (design D11): refusals in order, defaults, a set secret never printed, the model checks, HTML encoding.</summary>
public sealed class DevServerStartupTests
{
    private const string Secret = "sk-test-123";

    private static Func<string, string?> Env(params (string, string)[] values) => name => values.Where(v => v.Item1 == name).Select(v => v.Item2).FirstOrDefault();

    private static DevServerStartupException Refused(string[] args, Func<string, string?> env) =>
        Assert.Throws<DevServerStartupException>(() => DevServerOptions.Parse(args, env));

    [Fact]
    public void Production_is_refused_with_exit_2_and_the_spec_message()
    {
        var e = Refused(["--model", "samples/backoffice"], Env(("KARU_OIDC_CLIENT_SECRET", Secret)));
        Assert.Equal(2, e.ExitCode);
        Assert.Equal(["Karu.DevIdentityServer runs in Development only; start it with --environment Development."], e.Messages);
        Assert.DoesNotContain(Secret, e.Message);
    }

    [Theory]
    [InlineData("Staging")]
    [InlineData("Production")]
    public void Other_environments_are_refused_by_flag_and_by_variable(string environment)
    {
        Assert.Equal(DevServerOptions.RefusedMessage, Refused(["--model", "m", "--environment", environment], Env(("KARU_OIDC_CLIENT_SECRET", Secret))).Message);
        Assert.Equal(DevServerOptions.RefusedMessage, Refused(["--model", "m"], Env(("ASPNETCORE_ENVIRONMENT", environment), ("KARU_OIDC_CLIENT_SECRET", Secret))).Message);
    }

    [Fact]
    public void Development_by_flag_or_by_variable_is_accepted()
    {
        Assert.Equal("m", DevServerOptions.Parse(["--model", "m", "--environment", "Development"], Env(("KARU_OIDC_CLIENT_SECRET", Secret))).ModelFolder);
        Assert.Equal("m", DevServerOptions.Parse(["--model=m"], Env(("ASPNETCORE_ENVIRONMENT", "Development"), ("KARU_OIDC_CLIENT_SECRET", Secret))).ModelFolder);
        // the flag wins over the variable
        Assert.Equal("m", DevServerOptions.Parse(["--model", "m", "--environment", "Development"], Env(("ASPNETCORE_ENVIRONMENT", "Production"), ("KARU_OIDC_CLIENT_SECRET", Secret))).ModelFolder);
    }

    [Fact]
    public void No_secret_prints_the_message_and_exits_2()
    {
        var e = Refused(["--model", "samples/backoffice", "--environment", "Development"], Env());
        Assert.Equal(2, e.ExitCode);
        Assert.Equal(["Set KARU_OIDC_CLIENT_SECRET to the client secret the runtime uses."], e.Messages);
        Assert.Equal(2, Refused(["--model", "m", "--environment", "Development"], Env(("KARU_OIDC_CLIENT_SECRET", "  "))).ExitCode);
    }

    [Fact]
    public void Defaults_are_karu_dev_and_the_runtime_redirect_uri_and_a_set_secret_is_never_printed()
    {
        var o = DevServerOptions.Parse(["--model", "m", "--environment", "Development"], Env(("KARU_OIDC_CLIENT_SECRET", Secret)));
        Assert.Equal("karu-dev", o.ClientId);
        Assert.Equal("http://localhost:5180/signin-oidc", o.RedirectUri);
        Assert.Equal(Secret, o.ClientSecret);
        Assert.DoesNotContain(Secret, o.ToString());
        var custom = DevServerOptions.Parse(["--model", "m", "--client-id=c1", "--redirect-uri", "http://x/cb", "--environment", "Development"], Env(("KARU_OIDC_CLIENT_SECRET", Secret)));
        Assert.Equal(("c1", "http://x/cb"), (custom.ClientId, custom.RedirectUri));
    }

    [Fact]
    public void Refusals_are_checked_in_order_environment_options_secret()
    {
        // environment before options and secret
        Assert.Equal(DevServerOptions.RefusedMessage, Refused([], Env()).Message);
        // options before secret
        Assert.Equal("No model folder: pass --model <folder>.", Refused(["--environment", "Development"], Env()).Message);
        Assert.Equal("--client-id needs a value.", Refused(["--environment", "Development", "--model", "m", "--client-id"], Env()).Message);
    }

    [Fact]
    public void A_missing_model_folder_stops_startup_with_exit_2()
    {
        var e = Assert.Throws<DevServerStartupException>(() => DevServerHost.Build(new DevServerOptions("/no/such/model", Secret), ["--environment", "Development"]));
        Assert.Equal(2, e.ExitCode);
        Assert.Contains("does not exist", e.Message);
        Assert.DoesNotContain(Secret, e.Message);
    }

    [Fact]
    public void A_model_without_dev_users_is_refused_with_exit_2()
    {
        var e = Assert.Throws<DevServerStartupException>(() => DevServerHost.Build(new DevServerOptions(ServerFixture.Fixture("no-dev-users"), Secret), ["--environment", "Development"]));
        Assert.Equal(2, e.ExitCode);
        Assert.Contains("declares no devIdentity users", e.Message);
        Assert.DoesNotContain(Secret, e.Message);
    }

    [Fact]
    public void A_model_with_errors_prints_its_diagnostics_and_exits_2()
    {
        using var temp = new TempModel("schemaVersion: 1\nname: broken\nlabel: Broken\nfeatures: [missing]\n",
            ("infra/datasources.yaml", "default: { dialect: sqlite, file: data/broken.db }\n"));
        var e = Assert.Throws<DevServerStartupException>(() => DevServerHost.Build(new DevServerOptions(temp.Path, Secret), ["--environment", "Development"]));
        Assert.Equal(2, e.ExitCode);
        Assert.True(e.Messages.Count >= 2, e.Message);
        Assert.Contains("KARU", e.Messages[0]);
        Assert.Contains("model has errors", e.Messages[^1]);
        Assert.DoesNotContain(Secret, e.Message);
    }

    [Fact]
    public void The_sign_in_page_HTML_encodes_every_value()
    {
        const string evil = "<b>x</b>&\"q\"";
        var html = SignInPage.Render("/a\"b", [new Karu.Metamodel.Infra.DevUserDef("a" + evil, ["R<1>", "R&2"])],
            [new("st" + evil, "v" + evil)], "e" + evil);
        Assert.Contains("a&lt;b&gt;x&lt;/b&gt;&amp;&quot;q&quot;", html);
        Assert.Contains("<span class=\"roles\">R&lt;1&gt;, R&amp;2</span>", html);
        Assert.Contains("name=\"st&lt;b&gt;x&lt;/b&gt;&amp;&quot;q&quot;\" value=\"v&lt;b&gt;x&lt;/b&gt;", html);
        Assert.Contains("action=\"/a&quot;b\"", html);
        Assert.Contains("class=\"error\" role=\"alert\">e&lt;b&gt;", html);
        Assert.DoesNotContain("<b>", html);
        Assert.DoesNotContain("R<1>", html);
    }

    [Fact]
    public async Task Posted_and_requested_values_are_HTML_encoded_on_the_served_page()
    {
        var fixture = new ServerFixture();
        await fixture.InitializeAsync();
        try
        {
            using var response = await fixture.PostAuthorize(fixture.AuthorizationRequest(null, ("state", "\"><script>alert(1)</script>")), "<i>boss</i>");
            var html = await response.Content.ReadAsStringAsync();
            Assert.Contains("&lt;i&gt;boss&lt;/i&gt; is not a development user.", html);
            Assert.Contains("value=\"&quot;&gt;&lt;script&gt;alert(1)&lt;/script&gt;\"", html);
            Assert.DoesNotContain("<script>", html);
            Assert.DoesNotContain("<i>boss</i>", html);
        }
        finally { await fixture.DisposeAsync(); }
    }

    private sealed class TempModel : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory("karu-devidp-").FullName;

        public TempModel(string appYaml, params (string File, string Text)[] files)
        {
            File.WriteAllText(System.IO.Path.Combine(Path, "app.yaml"), appYaml);
            foreach (var (file, text) in files)
            {
                var full = System.IO.Path.Combine(Path, file);
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
                File.WriteAllText(full, text);
            }
        }

        public void Dispose() => Directory.Delete(Path, true);
    }
}
