using System.Security.Cryptography;
using System.Text.RegularExpressions;
using YamlDotNet.RepresentationModel;

namespace Karu.Tools.Tests;

/// <summary>Pins .github/workflows/ci.yml, the Playwright CI settings and the README branch-protection text.</summary>
public sealed class WorkflowTests
{
    const string Checkout = "actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1 # v7.0.1";
    const string SetupDotnet = "actions/setup-dotnet@a98b56852c35b8e3190ac28c8c2271da59106c68 # v6.0.0";
    const string SetupNode = "actions/setup-node@949feb2413d6458794dcd2491c4babbbce0c15c1 # v7.1.0";
    const string SdkConsumersSha256 = "19ca5c77b1d50021de58acc23113eacc0108413cda483a17c5d2e454808f1f46";

    static readonly string[] JobIds = ["backend", "sample", "web", "licences", "agent-trailers"];

    static string Repo => ToolRunner.Repository();
    static string CiPath => Path.Combine(Repo, ".github", "workflows", "ci.yml");
    static string CiText => File.ReadAllText(CiPath).Replace("\r\n", "\n");

    static YamlMappingNode Root()
    {
        var yaml = new YamlStream();
        yaml.Load(new StringReader(CiText));
        return (YamlMappingNode)yaml.Documents[0].RootNode;
    }

    static YamlNode? Get(YamlNode node, string key) =>
        node is YamlMappingNode map && map.Children.TryGetValue(new YamlScalarNode(key), out var v) ? v : null;

    static string? Str(YamlNode node, string key) => (Get(node, key) as YamlScalarNode)?.Value;

    static YamlMappingNode Jobs() => (YamlMappingNode)Get(Root(), "jobs")!;

    static YamlMappingNode Job(string id) => (YamlMappingNode)Get(Jobs(), id)!;

    static List<YamlMappingNode> Steps(string job) =>
        ((YamlSequenceNode)Get(Job(job), "steps")!).Children.Cast<YamlMappingNode>().ToList();

    static IEnumerable<string> Keys(YamlNode node) => ((YamlMappingNode)node).Children.Keys.Select(k => ((YamlScalarNode)k).Value!);

    static IEnumerable<string> AllKeys(YamlNode node)
    {
        switch (node)
        {
            case YamlMappingNode map:
                foreach (var (k, v) in map.Children)
                {
                    yield return ((YamlScalarNode)k).Value!;
                    foreach (var inner in AllKeys(v)) yield return inner;
                }
                break;
            case YamlSequenceNode seq:
                foreach (var item in seq.Children)
                    foreach (var inner in AllKeys(item)) yield return inner;
                break;
        }
    }

    /// <summary>The step's action (uses) or command (run), to compare step order.</summary>
    static string Action(YamlMappingNode step) => Str(step, "uses") is { } u ? u.Split('@')[0] : Str(step, "run")!;

    static List<string> Uses() =>
        CiText.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("- uses:") || l.StartsWith("uses:"))
            .Select(l => l[(l.IndexOf("uses:", StringComparison.Ordinal) + 5)..].Trim()).ToList();

    [Fact]
    public void Workflow_has_the_five_jobs_named_after_their_ids()
    {
        Assert.Equal(JobIds, Keys(Jobs()).ToArray());
        foreach (var id in JobIds)
        {
            Assert.Equal(id, Str(Job(id), "name"));
            Assert.Equal("ubuntu-latest", Str(Job(id), "runs-on"));
        }
        Assert.Equal("CI", Str(Root(), "name"));
    }

    [Fact]
    public void Triggers_are_exactly_push_and_pull_request_and_the_only_permission_is_contents_read()
    {
        var root = Root();
        Assert.Equal(new[] { "push", "pull_request" }, Keys(Get(root, "on")!).ToArray());

        var permissions = Get(root, "permissions")!;
        Assert.Equal(new[] { "contents" }, Keys(permissions).ToArray());
        Assert.Equal("read", Str(permissions, "contents"));
        foreach (var id in JobIds) Assert.Null(Get(Job(id), "permissions"));
        Assert.Equal(1, AllKeys(root).Count(k => k == "permissions"));

        Assert.DoesNotContain("secrets.", CiText);
        Assert.DoesNotContain("pull_request_target", CiText);
        Assert.Null(Get(root, "concurrency"));
    }

    [Fact]
    public void Every_uses_is_pinned_by_commit_with_a_version_comment()
    {
        var uses = Uses();
        Assert.Equal(12, uses.Count); // 5 checkouts, 5 setup-dotnet, 2 setup-node
        var pin = new Regex(@"^[\w.-]+/[\w.-]+@[0-9a-f]{40} # v\d+(\.\d+)*$");
        foreach (var u in uses) Assert.Matches(pin, u);
        Assert.Equal(CiText.Split('\n').Count(l => l.Contains("uses:")), uses.Count);
        Assert.Equal(new[] { Checkout, SetupDotnet, SetupNode }.Order(StringComparer.Ordinal), uses.Distinct().Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Checkout_and_setup_dotnet_use_the_same_shas_as_sdk_consumers()
    {
        var sdk = File.ReadAllText(Path.Combine(Repo, ".github", "workflows", "sdk-consumers.yml")).Replace("\r\n", "\n");
        var sdkUses = sdk.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("- uses:"))
            .Select(l => l["- uses:".Length..].Trim()).ToList();
        foreach (var name in new[] { "actions/checkout@", "actions/setup-dotnet@" })
        {
            var expected = sdkUses.Single(u => u.StartsWith(name));
            foreach (var u in Uses().Where(u => u.StartsWith(name))) Assert.Equal(expected, u);
            Assert.Contains(Uses(), u => u.StartsWith(name));
        }
    }

    [Fact]
    public void Sdk_consumers_workflow_is_byte_identical()
    {
        var bytes = File.ReadAllBytes(Path.Combine(Repo, ".github", "workflows", "sdk-consumers.yml"));
        Assert.Equal(SdkConsumersSha256, Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
    }

    [Fact]
    public void Failures_are_not_masked()
    {
        var root = Root();
        Assert.Equal("bash", Str(Get(Get(root, "defaults")!, "run")!, "shell"));
        foreach (var id in JobIds)
        {
            Assert.True(int.TryParse(Str(Job(id), "timeout-minutes"), out var minutes) && minutes > 0, $"{id} timeout");
        }
        Assert.Equal(new[] { "60", "20", "30", "15", "10" }, JobIds.Select(id => Str(Job(id), "timeout-minutes")).ToArray());
        Assert.DoesNotContain("continue-on-error", AllKeys(root));
        Assert.DoesNotContain("shell", JobIds.SelectMany(id => Steps(id)).SelectMany(s => Keys(s)));

        foreach (var run in JobIds.SelectMany(id => Steps(id)).Select(s => Str(s, "run")).Where(r => r is not null))
        {
            Assert.DoesNotContain("|| true", run);
            Assert.DoesNotContain("|| :", run);
            Assert.DoesNotContain("set +e", run);
            Assert.DoesNotContain("|", run!.Replace("||", ""));
        }
        Assert.DoesNotContain("continue-on-error", CiText);
    }

    [Fact]
    public void Every_checkout_drops_credentials()
    {
        foreach (var step in JobIds.SelectMany(id => Steps(id)).Where(s => Str(s, "uses")?.StartsWith("actions/checkout@") == true))
            Assert.Equal("false", Str(Get(step, "with")!, "persist-credentials"));
        Assert.Equal(5, JobIds.SelectMany(id => Steps(id)).Count(s => Str(s, "uses")?.StartsWith("actions/checkout@") == true));
    }

    [Fact]
    public void Backend_job_runs_tests_against_postgres_and_sqlserver_services()
    {
        var job = Job("backend");
        var postgres = Get(Get(job, "services")!, "postgres")!;
        Assert.Equal("postgres:17", Str(postgres, "image"));
        var env = Get(postgres, "env")!;
        foreach (var key in new[] { "POSTGRES_USER", "POSTGRES_PASSWORD", "POSTGRES_DB" }) Assert.Equal("karu", Str(env, key));
        Assert.Equal(new[] { "5432:5432" }, ((YamlSequenceNode)Get(postgres, "ports")!).Children.Select(c => ((YamlScalarNode)c).Value!).ToArray());
        var options = Regex.Replace(Str(postgres, "options")!, @"\s+", " ").Trim();
        Assert.Equal("--health-cmd \"pg_isready -U karu\" --health-interval 5s --health-timeout 5s --health-retries 20", options);

        Assert.Equal("Host=localhost;Port=5432;Username=karu;Password=karu;Database=karu", Str(Get(job, "env")!, "KARU_TEST_POSTGRES"));
        Assert.Contains("throwaway for the service container, not a secret", CiText);

        const string password = "Karu-ci-2019";
        var sqlserver = Get(Get(job, "services")!, "sqlserver")!;
        Assert.Equal(new[] { "postgres", "sqlserver" }, Keys(Get(job, "services")!).ToArray());
        Assert.Equal("mcr.microsoft.com/mssql/server:2019-latest", Str(sqlserver, "image"));
        Assert.Equal(new[] { "1433:1433" }, ((YamlSequenceNode)Get(sqlserver, "ports")!).Children.Select(c => ((YamlScalarNode)c).Value!).ToArray());
        var sqlEnv = Get(sqlserver, "env")!;
        Assert.Equal(new[] { "ACCEPT_EULA", "MSSQL_PID", "MSSQL_SA_PASSWORD" }, Keys(sqlEnv).ToArray());
        Assert.Equal("Y", Str(sqlEnv, "ACCEPT_EULA"));
        Assert.Equal("Developer", Str(sqlEnv, "MSSQL_PID"));
        Assert.Equal(password, Str(sqlEnv, "MSSQL_SA_PASSWORD"));
        var sqlOptions = Regex.Replace(Str(sqlserver, "options")!, @"\s+", " ").Trim();
        Assert.Equal(
            "--health-cmd \"/opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P " + password + " -Q 'SELECT 1' -b\" --health-interval 10s --health-timeout 5s --health-retries 30",
            sqlOptions);

        var jobEnv = Get(job, "env")!;
        Assert.Equal("Server=localhost,1433;User Id=sa;Password=" + password + ";Database=karu;TrustServerCertificate=true", Str(jobEnv, "KARU_TEST_SQLSERVER"));
        Assert.Equal("true", Str(jobEnv, "KARU_TEST_SQLSERVER_REQUIRED"));
        // The same throwaway password in the service, the health command, the job env and the database step.
        Assert.Equal(4, CiText.Split(password).Length - 1);
        Assert.Contains(
            "# ACCEPT_EULA accepts Microsoft's licence for this image, which Karu uses for development and CI only. The password is a\n      # throwaway for the service container, not a secret.\n      sqlserver:",
            CiText);

        var steps = Steps("backend");
        Assert.Equal(
            new[]
            {
                "actions/checkout", "actions/setup-dotnet", "dotnet restore Karu.slnx", "dotnet build-server shutdown",
                "dotnet build Karu.slnx --no-restore -p:UseSharedCompilation=false", "Raise PostgreSQL max_connections",
                "Create SQL Server database", "dotnet test Karu.slnx --no-build",
            },
            steps.Select(s => Str(s, "name") is "Raise PostgreSQL max_connections" or "Create SQL Server database" ? Str(s, "name")! : Action(s)).ToArray());

        // A stock postgres:17 allows 100 connections; the suite needs the dev container's 300 (first CI run: 53300).
        var raise = steps[5];
        Assert.Equal("${{ job.services.postgres.id }}", Str(Get(raise, "env")!, "PG"));
        var run = Str(raise, "run")!;
        Assert.StartsWith("docker exec \"$PG\" psql -U karu -d karu -c \"ALTER SYSTEM SET max_connections = 300\" && docker restart \"$PG\" && ", run);
        Assert.Contains("pg_isready -U karu -d karu", run);
        Assert.EndsWith("&& test \"$(docker exec \"$PG\" psql -U karu -d karu -tAc 'show max_connections')\" = 300", run);

        // -b makes sqlcmd exit non-zero on a SQL error, so a failure stops the job.
        var database = steps[6];
        Assert.Equal("Create SQL Server database", Str(database, "name"));
        Assert.Equal(new[] { "MSSQL" }, Keys(Get(database, "env")!).ToArray());
        Assert.Equal("${{ job.services.sqlserver.id }}", Str(Get(database, "env")!, "MSSQL"));
        Assert.Equal("docker exec \"$MSSQL\" /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P " + password + " -b -Q \"CREATE DATABASE karu\"", Str(database, "run"));
        Assert.Equal("dotnet test Karu.slnx --no-build", Str(steps[7], "run"));
    }

    [Fact]
    public void Sample_job_builds_then_validates_checks_migrations_and_tests_in_separate_steps()
    {
        var steps = Steps("sample");
        Assert.Equal(
            new[]
            {
                "actions/checkout", "actions/setup-dotnet", "dotnet restore Karu.slnx",
                "dotnet build Karu.slnx --no-restore -p:UseSharedCompilation=false",
                "dotnet run --no-build --project src/Karu.Cli -- validate samples/backoffice",
                "dotnet run --no-build --project src/Karu.Cli -- migrations check samples/backoffice",
                "dotnet run --no-build --project src/Karu.Cli -- test samples/backoffice",
                // add-storage-mapping 13.3: the mapped sample, then its fixture database and the mapping check.
                "dotnet run --no-build --project src/Karu.Cli -- validate samples/legacy-orders",
                "dotnet run --no-build --project src/Karu.Cli -- fmt --check samples/legacy-orders",
                "dotnet run --no-build --project src/Karu.Cli -- test samples/legacy-orders",
                "rm -f samples/legacy-orders/data/legacy-orders.db\nmkdir -p samples/legacy-orders/data\npython3 -c \"import sqlite3; c = sqlite3.connect('samples/legacy-orders/data/legacy-orders.db'); c.executescript(open('samples/legacy-orders/fixtures/sqlite.sql').read()); c.commit(); c.close()\"\n",
                "dotnet run --no-build --project src/Karu.Cli -- db verify samples/legacy-orders",
            },
            steps.Select(Action).ToArray());
    }

    [Fact]
    public void Web_job_runs_the_four_commands_in_order_in_the_web_folder()
    {
        var steps = Steps("web");
        Assert.Equal(new[] { "actions/checkout", "actions/setup-dotnet", "actions/setup-node" }, steps.Take(3).Select(Action).ToArray());
        var node = Get(steps[2], "with")!;
        Assert.Equal("24", Str(node, "node-version"));
        Assert.Equal("npm", Str(node, "cache"));
        Assert.Equal("web/package-lock.json", Str(node, "cache-dependency-path"));

        var commands = steps.Skip(3).ToList();
        Assert.Equal(new[] { "npm ci", "npm run build", "npx playwright install --with-deps chromium", "npx playwright test" },
            commands.Select(Action).ToArray());
        foreach (var c in commands) Assert.Equal("web", Str(c, "working-directory"));
    }

    [Fact]
    public void Licences_job_restores_installs_without_scripts_then_checks()
    {
        var steps = Steps("licences");
        Assert.Equal(
            new[]
            {
                "actions/checkout", "actions/setup-dotnet", "actions/setup-node", "dotnet restore Karu.slnx",
                "npm ci --ignore-scripts", "dotnet run tools/licence-check.cs",
            },
            steps.Select(Action).ToArray());
        Assert.Equal("web", Str(steps[4], "working-directory"));
        Assert.Null(Str(steps[5], "working-directory"));
    }

    [Fact]
    public void Agent_trailers_job_checks_the_pull_request_range_through_env()
    {
        var job = Job("agent-trailers");
        Assert.Equal("github.event_name == 'pull_request'", Str(job, "if"));
        var steps = Steps("agent-trailers");
        Assert.Equal(new[] { "actions/checkout", "actions/setup-dotnet", "dotnet run tools/agent-trailer-check.cs -- \"$BASE_SHA\" \"$HEAD_SHA\"" },
            steps.Select(Action).ToArray());

        var with = Get(steps[0], "with")!;
        Assert.Equal("${{ github.event.pull_request.head.sha }}", Str(with, "ref"));
        Assert.Equal("0", Str(with, "fetch-depth"));
        Assert.Equal("false", Str(with, "persist-credentials"));

        var env = Get(steps[2], "env")!;
        Assert.Equal("${{ github.event.pull_request.base.sha }}", Str(env, "BASE_SHA"));
        Assert.Equal("${{ github.event.pull_request.head.sha }}", Str(env, "HEAD_SHA"));
        Assert.DoesNotContain("${{", Str(steps[2], "run")!);
        Assert.DoesNotContain("github.event.before", CiText);
    }

    [Fact]
    public void Playwright_retries_once_and_forbids_only_when_ci_is_set()
    {
        var config = File.ReadAllText(Path.Combine(Repo, "web", "playwright.config.ts"));
        Assert.Contains("retries: process.env['CI'] ? 1 : 0,", config);
        Assert.Contains("forbidOnly: !!process.env['CI'],", config);
    }

    [Fact]
    public void Readme_lists_every_job_as_a_required_check_plus_review_and_branch_blocks()
    {
        var readme = File.ReadAllText(Path.Combine(Repo, "README.md")).Replace("\r\n", "\n");
        var start = readme.IndexOf("\n## Branch protection\n", StringComparison.Ordinal);
        Assert.True(start >= 0, "no '## Branch protection' section");
        var next = readme.IndexOf("\n## ", start + 4, StringComparison.Ordinal);
        var section = next < 0 ? readme[start..] : readme[start..next];

        var checks = section.Split('\n').Single(l => l.Contains("status checks"));
        foreach (var id in Keys(Jobs())) Assert.Contains($"`{id}`", checks);
        Assert.Contains("required approving review", section);
        Assert.Contains("force pushes", section);
        Assert.Contains("deletion", section);
        Assert.Contains("main", section);
    }
}
