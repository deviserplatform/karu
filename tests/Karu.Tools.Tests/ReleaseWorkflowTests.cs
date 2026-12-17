using System.Text.RegularExpressions;
using YamlDotNet.RepresentationModel;

namespace Karu.Tools.Tests;

/// <summary>Pins .github/workflows/release.yml (ADR-0029, ADR-0039, ADR-0040, ADR-0041, release-packaging spec).</summary>
public sealed class ReleaseWorkflowTests
{
    const string Checkout = "actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1 # v7.0.1";
    const string SetupDotnet = "actions/setup-dotnet@a98b56852c35b8e3190ac28c8c2271da59106c68 # v6.0.0";
    const string SetupNode = "actions/setup-node@949feb2413d6458794dcd2491c4babbbce0c15c1 # v7.1.0";
    const string Upload = "actions/upload-artifact@cf430e030ddbb5b0abf93d22962f4752f3646cd9 # v7.0.2";
    const string Download = "actions/download-artifact@9000827ccba6bdab643e8b6fd33ac0654aef8333 # v8.0.2";
    const string NuGetLogin = "NuGet/login@8d196754b4036150537f80ac539e15c2f1028841 # v1.2.0";

    static readonly string[] JobIds = ["version", "web", "binaries", "packages", "release", "nuget"];

    static readonly string[] SdkPackages =
        ["Karu.Metamodel", "Karu.Extensions.Sdk", "Karu.Extensions", "Karu.Model", "Karu.Extensions.Testing", "Karu.Extensions.Generator"];

    static string Repo => ToolRunner.Repository();
    static string Text => File.ReadAllText(Path.Combine(Repo, ".github", "workflows", "release.yml")).Replace("\r\n", "\n");

    static YamlMappingNode Root()
    {
        var yaml = new YamlStream();
        yaml.Load(new StringReader(Text));
        return (YamlMappingNode)yaml.Documents[0].RootNode;
    }

    static YamlNode? Get(YamlNode node, string key) =>
        node is YamlMappingNode map && map.Children.TryGetValue(new YamlScalarNode(key), out var v) ? v : null;

    static string? Str(YamlNode node, string key) => (Get(node, key) as YamlScalarNode)?.Value;

    static YamlMappingNode Job(string id) => (YamlMappingNode)Get(Get(Root(), "jobs")!, id)!;

    static List<YamlMappingNode> Steps(string job) =>
        ((YamlSequenceNode)Get(Job(job), "steps")!).Children.Cast<YamlMappingNode>().ToList();

    static IEnumerable<string> Keys(YamlNode node) => ((YamlMappingNode)node).Children.Keys.Select(k => ((YamlScalarNode)k).Value!);

    static IEnumerable<string> AllKeys(YamlNode node) => node switch
    {
        YamlMappingNode map => map.Children.SelectMany(kv => AllKeys(kv.Value).Prepend(((YamlScalarNode)kv.Key).Value!)),
        YamlSequenceNode seq => seq.Children.SelectMany(AllKeys),
        _ => [],
    };

    static string Runs(string job) => string.Join("\n", Steps(job).Select(s => Str(s, "run")).OfType<string>());

    [Fact]
    public void Workflow_has_its_six_jobs_and_starts_by_hand_only_with_a_version()
    {
        var root = Root();
        Assert.Equal("Release", Str(root, "name"));
        Assert.Equal(JobIds, Keys(Get(root, "jobs")!).ToArray());

        // ADR-0041: no tag trigger; a pushed tag starts nothing.
        Assert.Equal(new[] { "workflow_dispatch" }, Keys(Get(root, "on")!).ToArray());
        var inputs = Get(Get(Get(root, "on")!, "workflow_dispatch")!, "inputs")!;
        Assert.Equal(new[] { "version", "dry_run" }, Keys(inputs).ToArray());
        Assert.Equal("true", Str(Get(inputs, "version")!, "required"));
        Assert.Equal("string", Str(Get(inputs, "version")!, "type"));
        Assert.Equal("boolean", Str(Get(inputs, "dry_run")!, "type"));
        Assert.Equal("false", Str(Get(inputs, "dry_run")!, "default"));
        Assert.DoesNotContain("tags:", Text);

        // One release at a time, never cancelled.
        var concurrency = Get(root, "concurrency")!;
        Assert.Equal("release", Str(concurrency, "group"));
        Assert.Equal("false", Str(concurrency, "cancel-in-progress"));
        Assert.Equal("bash", Str(Get(Get(root, "defaults")!, "run")!, "shell"));
    }

    [Fact]
    public void Only_the_release_job_can_write_and_it_runs_only_when_not_a_dry_run()
    {
        var root = Root();
        Assert.Equal(new[] { "contents" }, Keys(Get(root, "permissions")!).ToArray());
        Assert.Equal("read", Str(Get(root, "permissions")!, "contents"));
        foreach (var id in JobIds.Where(id => id is not ("release" or "nuget"))) Assert.Null(Get(Job(id), "permissions"));

        var release = Job("release");
        Assert.Equal(new[] { "contents" }, Keys(Get(release, "permissions")!).ToArray());
        Assert.Equal("write", Str(Get(release, "permissions")!, "contents"));
        Assert.Equal("${{ !inputs.dry_run }}", Str(release, "if"));
        Assert.Equal(new[] { "version", "binaries", "packages" },
            ((YamlSequenceNode)Get(release, "needs")!).Children.Select(n => ((YamlScalarNode)n).Value).ToArray());

        // No repository secret: the only token is the job's own, given to gh through env in the version check and the
        // release. The one secret, the nuget.org user name, is read by the nuget job (see its test).
        Assert.Equal(new[] { "secrets.NUGET_USER" }, Regex.Matches(Text, @"secrets\.\w+").Select(m => m.Value).ToArray());
        Assert.DoesNotContain("pull_request", Text);
        Assert.Equal(2, Regex.Matches(Text, @"github\.token").Count);
        Assert.Contains("github.token", Text[Text.IndexOf("\n  version:", StringComparison.Ordinal)..Text.IndexOf("\n  web:", StringComparison.Ordinal)]);
        Assert.Contains("github.token", Text[Text.IndexOf("\n  release:", StringComparison.Ordinal)..Text.IndexOf("\n  nuget:", StringComparison.Ordinal)]);
    }

    [Fact]
    public void Release_job_rechecks_the_tag_then_creates_it_on_the_built_commit_with_the_release()
    {
        var step = Steps("release").Single(s => Str(s, "name") == "Create the tag and the GitHub Release");
        var env = Get(step, "env")!;
        Assert.Equal("${{ github.sha }}", Str(env, "SHA"));
        Assert.Equal("${{ needs.version.outputs.version }}", Str(env, "VERSION"));
        Assert.Equal("${{ needs.version.outputs.prerelease }}", Str(env, "PRERELEASE"));

        var run = Str(step, "run")!;
        Assert.DoesNotContain("${{", run);
        Assert.DoesNotContain("--verify-tag", Text);
        var recheck = run.IndexOf("gh api \"repos/$REPOSITORY/git/matching-refs/tags/v$VERSION\" --jq '.[].ref'", StringComparison.Ordinal);
        var create = run.IndexOf(
            "gh release create \"v$VERSION\" dist/* --repo \"$REPOSITORY\" --target \"$SHA\" --title \"Karu v$VERSION\" --generate-notes \"${flags[@]}\"",
            StringComparison.Ordinal);
        Assert.True(recheck >= 0 && create > recheck, run);
        Assert.Contains("== *$'\\n'\"refs/tags/v$VERSION\"$'\\n'* ]]", run);
    }

    [Fact]
    public void Every_uses_is_pinned_by_commit_and_shared_actions_match_ci()
    {
        var uses = Text.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("- uses:") || l.StartsWith("uses:"))
            .Select(l => l[(l.IndexOf("uses:", StringComparison.Ordinal) + 5)..].Trim()).ToList();
        Assert.Equal(Text.Split('\n').Count(l => l.Contains("uses:")), uses.Count);
        foreach (var u in uses) Assert.Matches(@"^[\w-]+/[\w-]+@[0-9a-f]{40} # v\d+\.\d+\.\d+$", u);
        Assert.Equal(new[] { Checkout, Download, NuGetLogin, SetupDotnet, SetupNode, Upload }.Order(StringComparer.Ordinal),
            uses.Distinct().Order(StringComparer.Ordinal));

        var ci = File.ReadAllText(Path.Combine(Repo, ".github", "workflows", "ci.yml"));
        foreach (var action in new[] { Checkout, SetupDotnet, SetupNode }) Assert.Contains(action, ci);
        foreach (var checkout in Steps("web").Concat(Steps("binaries")).Concat(Steps("packages")).Where(s => Str(s, "uses") == Checkout.Split(' ')[0]))
            Assert.Equal("false", Str(Get(checkout, "with")!, "persist-credentials"));
    }

    [Fact]
    public void Failures_are_not_masked_and_every_job_has_a_timeout()
    {
        var root = Root();
        foreach (var id in JobIds)
            Assert.True(int.TryParse(Str(Job(id), "timeout-minutes"), out var minutes) && minutes > 0, $"{id} timeout");
        Assert.DoesNotContain("continue-on-error", AllKeys(root));
        Assert.DoesNotContain("shell", JobIds.SelectMany(id => Steps(id)).SelectMany(s => Keys(s)));
        foreach (var run in JobIds.Select(Runs))
        {
            Assert.DoesNotContain("|| true", run);
            Assert.DoesNotContain("|| :", run);
            Assert.DoesNotContain("set +e", run);
            Assert.DoesNotContain("|", run.Replace("||", ""));
        }
        Assert.Equal("false", Str(Get(Job("binaries"), "strategy")!, "fail-fast"));
    }

    [Fact]
    public void Binaries_cover_six_runtime_identifiers_on_native_runners()
    {
        var include = (YamlSequenceNode)Get(Get(Get(Job("binaries"), "strategy")!, "matrix")!, "include")!;
        var matrix = include.Children.Select(n => (Str(n, "rid"), Str(n, "os"))).ToArray();
        Assert.Equal(new (string?, string?)[]
        {
            ("linux-x64", "ubuntu-latest"), ("linux-arm64", "ubuntu-24.04-arm"),
            ("win-x64", "windows-latest"), ("win-arm64", "windows-11-arm"),
            ("osx-x64", "macos-15-intel"), ("osx-arm64", "macos-latest"),
        }, matrix);
    }

    [Fact]
    public void Bundles_are_self_contained_single_files_smoke_tested_before_they_are_archived()
    {
        var run = Runs("binaries");
        Assert.Contains("for project in src/Karu.Cli src/Karu.Runtime; do", run);
        foreach (var flag in new[] { "-r \"$RID\"", "--self-contained", "-p:PublishSingleFile=true", "-p:IncludeNativeLibrariesForSelfExtract=true",
                     "-p:DebugType=embedded", "-p:Version=\"$VERSION\"", "-p:UseSharedCompilation=false" })
            Assert.Contains(flag, run);
        Assert.DoesNotContain("PublishTrimmed", Text);
        Assert.DoesNotContain("PublishAot", Text);
        Assert.DoesNotContain("-p:AssemblyName", Text);
        Assert.Contains("mv \"stage/$BUNDLE/bin/Karu.Runtime$ext\" \"stage/$BUNDLE/bin/karu-runtime$ext\"", run);

        var names = Steps("binaries").Select(s => Str(s, "name") ?? Str(s, "uses")!.Split('@')[0]).ToList();
        Assert.True(names.IndexOf("Smoke test the bundle") > names.IndexOf("Build sample extensions"));
        Assert.True(names.IndexOf("Archive the bundle") > names.IndexOf("Smoke test the bundle"));
        Assert.Contains("dotnet run tools/release-smoke.cs -- bundle \"stage/$BUNDLE\" samples/backoffice --version \"$VERSION\"", run);
        Assert.Contains("tar -czf \"$BUNDLE.tar.gz\" \"$BUNDLE\"", run);
        Assert.Contains("-DestinationPath '$BUNDLE.zip'", run);
    }

    [Fact]
    public void Windows_bundles_copy_the_sni_licence_and_fail_when_it_is_missing()
    {
        var step = Steps("binaries").Single(s => Str(s, "name") == "Add schemas, licence and readme");
        var run = Str(step, "run")!;
        var windows = run[run.IndexOf("if [ \"$RUNNER_OS\" = Windows ]; then", StringComparison.Ordinal)..];
        Assert.Contains("packages=\"$(dotnet nuget locals global-packages --list)\"", windows);
        Assert.Contains("src/Karu.Data.SqlServer/obj/project.assets.json", windows);
        Assert.Contains("Microsoft.Data.SqlClient.SNI.runtime/", windows);
        Assert.Contains("licence=\"$packages/microsoft.data.sqlclient.sni.runtime/$sni/LICENSE.txt\"", windows);
        Assert.Contains("if [ ! -f \"$licence\" ]; then echo \"missing $licence\" >&2; exit 1; fi", windows);
        Assert.Contains("cp \"$licence\" \"stage/$BUNDLE/Microsoft.Data.SqlClient.SNI.LICENSE.txt\"", windows);
        Assert.EndsWith("fi", windows.TrimEnd());
        Assert.DoesNotContain("SNI", run[..run.IndexOf("if [ \"$RUNNER_OS\" = Windows ]; then", StringComparison.Ordinal)]);
    }

    [Fact]
    public void Packages_job_packs_the_six_sdk_packages_and_smoke_tests_them()
    {
        var run = Runs("packages");
        Assert.Contains($"for project in {string.Join(' ', SdkPackages)}; do", run);
        Assert.Contains("dotnet pack \"src/$project\" -c Release -o out/nupkg -p:Version=\"$VERSION\"", run);
        Assert.Contains("dotnet run tools/release-smoke.cs -- packages out/nupkg samples/backoffice --version \"$VERSION\"", run);
        foreach (var package in SdkPackages)
        {
            var csproj = File.ReadAllText(Path.Combine(Repo, "src", package, package + ".csproj"));
            Assert.Contains("<IsPackable>true</IsPackable>", csproj);
        }
    }

    [Fact]
    public void Packages_job_packs_the_cli_tool_after_the_sdk_and_smoke_tests_it_from_the_feed()
    {
        var steps = Steps("packages");
        var names = steps.Select(s => Str(s, "name") ?? Str(s, "uses")!.Split('@')[0]).ToList();
        var sdk = names.IndexOf("Smoke test the packages");
        Assert.Equal(new[] { "Pack the CLI tool", "Build sample extensions", "Smoke test the CLI tool" }, names.Skip(sdk + 1).Take(3).ToArray());
        Assert.Equal("actions/upload-artifact", names[sdk + 4]);

        string Run(string name) => Str(steps[names.IndexOf(name)], "run")!;
        Assert.Equal("dotnet pack src/Karu.Cli -c Release -o out/nupkg -p:Version=\"$VERSION\" -p:UseSharedCompilation=false", Run("Pack the CLI tool"));
        Assert.Equal(Str(Steps("binaries").Single(s => Str(s, "name") == "Build sample extensions"), "run"), Run("Build sample extensions"));
        Assert.Equal("dotnet run tools/release-smoke.cs -- tool out/nupkg samples/backoffice --version \"$VERSION\"", Run("Smoke test the CLI tool"));

        var csproj = File.ReadAllText(Path.Combine(Repo, "src", "Karu.Cli", "Karu.Cli.csproj"));
        foreach (var property in new[] { "<IsPackable>true</IsPackable>", "<PackAsTool>true</PackAsTool>", "<ToolCommandName>karu</ToolCommandName>",
                     "<PackageId>Karu.Cli</PackageId>", "<AssemblyName>karu</AssemblyName>", "<PackageReadmeFile>README.md</PackageReadmeFile>" })
            Assert.Contains(property, csproj);
        Assert.DoesNotContain("RuntimeIdentifier", csproj);
        Assert.True(File.Exists(Path.Combine(Repo, "src", "Karu.Cli", "README.md")));
    }

    [Fact]
    public void Only_the_six_sdk_projects_and_the_cli_tool_are_packable()
    {
        var packable = Directory.GetFiles(Path.Combine(Repo, "src"), "*.csproj", SearchOption.AllDirectories)
            .Where(p => File.ReadAllText(p).Contains("<IsPackable>true</IsPackable>"))
            .Select(Path.GetFileNameWithoutExtension).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(SdkPackages.Append("Karu.Cli").Order(StringComparer.Ordinal).ToArray(), packable);
    }

    [Fact]
    public void Nuget_job_pushes_the_smoke_tested_packages_with_trusted_publishing_after_the_release()
    {
        var job = Job("nuget");
        Assert.Equal("${{ !inputs.dry_run }}", Str(job, "if"));
        Assert.Equal(new[] { "version", "release" },
            ((YamlSequenceNode)Get(job, "needs")!).Children.Select(n => ((YamlScalarNode)n).Value).ToArray());

        // nuget.org's policy names release.yml and the nuget environment; the job can mint an OIDC token and nothing more.
        Assert.Equal("nuget", Str(Get(job, "environment")!, "name"));
        var permissions = Get(job, "permissions")!;
        Assert.Equal(new[] { "contents", "id-token" }, Keys(permissions).ToArray());
        Assert.Equal("read", Str(permissions, "contents"));
        Assert.Equal("write", Str(permissions, "id-token"));
        Assert.Single(Regex.Matches(Text, "id-token"));

        // It pushes the packages job's artifact, the files the smoke test checked, and never builds or checks out code.
        var steps = Steps("nuget");
        Assert.Equal(new[] { Download.Split(' ')[0], SetupDotnet.Split(' ')[0], NuGetLogin.Split(' ')[0], null },
            steps.Select(s => Str(s, "uses")).ToArray());
        Assert.Equal("packages", Str(Get(steps[0], "with")!, "name"));
        Assert.Equal("dist", Str(Get(steps[0], "with")!, "path"));

        // The short-lived key is requested right before the push and reaches it through env, never inline.
        Assert.Equal("login", Str(steps[2], "id"));
        Assert.Equal("${{ secrets.NUGET_USER }}", Str(Get(steps[2], "with")!, "user"));
        Assert.Equal("${{ steps.login.outputs.NUGET_API_KEY }}", Str(Get(steps[3], "env")!, "NUGET_API_KEY"));
        Assert.Equal(
            "dotnet nuget push \"dist/*.nupkg\" --api-key \"$NUGET_API_KEY\" --source https://api.nuget.org/v3/index.json --skip-duplicate",
            Str(steps[3], "run"));
        Assert.Single(Regex.Matches(Text, "NUGET_API_KEY }}"));
    }

    [Fact]
    public void Version_comes_from_the_input_and_a_release_needs_main_and_a_new_tag()
    {
        var step = Steps("version").Single(s => Str(s, "id") == "version");
        var env = Get(step, "env")!;
        Assert.Equal("${{ inputs.version }}", Str(env, "VERSION_INPUT"));
        Assert.Equal("${{ inputs.dry_run }}", Str(env, "DRY_RUN"));
        Assert.Equal("${{ github.ref }}", Str(env, "REF"));
        Assert.Equal("${{ github.token }}", Str(env, "GH_TOKEN"));

        // The input reaches the script through env only, so it cannot inject shell.
        var run = Str(step, "run")!;
        Assert.DoesNotContain("${{", run);
        Assert.StartsWith("version=\"${VERSION_INPUT#v}\"\n", run);
        Assert.Contains(@"^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?$", run);
        Assert.Contains("if [ \"$DRY_RUN\" != true ]; then", run);
        Assert.Contains("if [ \"$REF\" != refs/heads/main ]; then", run);
        Assert.Contains("refs=\"$(gh api \"repos/$REPOSITORY/git/matching-refs/tags/v$version\" --jq '.[].ref')\"", run);
        Assert.Contains("== *$'\\n'\"refs/tags/v$version\"$'\\n'* ]]", run);
        Assert.Contains("if [[ \"$version\" == *-* ]]; then prerelease=true; else prerelease=false; fi", run);
        Assert.DoesNotContain("0.0.0-ci", Text);
    }
}
