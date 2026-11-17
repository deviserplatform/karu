using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>Group 2 acceptance: compare karu ui with the actual authenticated metadata endpoint, including
/// role-filtered icons and cache hits, rather than recreating the runtime's producer in the test.</summary>
public sealed class NavigationIconEndpointTests
{
    [Theory]
    [InlineData("manager.dev", true)]
    [InlineData("warehouse.dev", true)]
    [InlineData("sales.dev", true)]
    [InlineData("finance.dev", false)]
    public async Task Cli_matches_the_real_session_metadata_with_declared_and_omitted_icons(string user, bool hasCatalogue)
    {
        var root = Path.Combine(TestSupport.NewTempDir(), "icon-model");
        var fixture = Path.Combine(TestSupport.RepoRoot, "tests", "Karu.Cli.Tests", "fixtures", "ui-group-icon-access");
        try
        {
            Copy(fixture, root);
            Run("migrations", "add", root, "init");
            Run("migrate", root);
            await using var app = RuntimeHost.Build(new RuntimeOptions(root),
                TestSupport.Development("--urls", "http://127.0.0.1:0"), b => b.ClearProviders(),
                name => name == "KARU_MODEL_COMMIT" ? RuntimeFactory.Commit : null);
            await app.StartAsync();
            try
            {
                var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
                using var client = new HttpClient { BaseAddress = new Uri(address) };
                Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/metadata")).StatusCode);
                await TestSupport.SignIn(client, user);
                var cli = JsonNode.Parse(Run("ui", root, "--user", user))!.AsObject();
                Assert.Equal("", (string?)cli["modelCommit"]);
                cli.Remove("modelCommit");
                // A second request exercises the actual role-keyed metadata cache too.
                for (var request = 0; request < 2; request++)
                {
                    using var response = await client.GetAsync("/api/metadata");
                    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                    Assert.Equal(RuntimeFactory.Commit, response.Headers.GetValues("X-Karu-Model-Commit").Single());
                    var runtime = JsonNode.Parse(await response.Content.ReadAsStringAsync())!.AsObject();
                    Assert.Equal(RuntimeFactory.Commit, (string?)runtime["modelCommit"]);
                    runtime.Remove("modelCommit");
                    Assert.True(JsonNode.DeepEquals(cli, runtime), $"cli {cli.ToJsonString()}\nruntime {runtime.ToJsonString()}");
                    var groups = runtime["navigation"]!.AsArray();
                    if (hasCatalogue)
                    {
                        var catalogue = groups.Single(g => (string?)g!["label"]!["text"] == "Catalogue")!;
                        Assert.Equal("package", (string?)catalogue["icon"]);
                        if (user == "warehouse.dev") Assert.Single(catalogue["items"]!.AsArray());
                    }
                    else Assert.Empty(groups);
                    foreach (var group in groups.Where(g => (string?)g!["label"]!["text"] == "Reference"))
                        Assert.False(group!.AsObject().ContainsKey("icon"));
                }
            }
            finally { await app.StopAsync(); }
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static string Run(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.True(Karu.Cli.Program.Run(args, output, error) == 0, error.ToString());
        return output.ToString();
    }

    private static void Copy(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (var dir in Directory.GetDirectories(from)) Copy(dir, Path.Combine(to, Path.GetFileName(dir)));
    }
}
