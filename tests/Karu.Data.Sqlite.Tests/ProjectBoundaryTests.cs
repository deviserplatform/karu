using System.Xml.Linq;
using static Karu.Data.Sqlite.Tests.TestSupport;

namespace Karu.Data.Sqlite.Tests;

/// <summary>
/// Design D1: each driver and the query library may be referenced by exactly one production project, and only with
/// <c>PrivateAssets="compile"</c> (or <c>all</c>), so their types are not usable by projects that reference it.
/// </summary>
public class ProjectBoundaryTests
{
    /// <summary>One package prefix and a project allowed to reference it. A prefix may have several rules (Quartz: the
    /// model project and the runtime host); a project not named by any rule of the prefix may not reference it.
    /// <paramref name="PrivateCompile"/> demands <c>PrivateAssets</c> of <c>compile</c> or <c>all</c> (the project hides the
    /// package's types from its dependents); a top-level host that nothing references needs no such hiding.</summary>
    private sealed record Rule(string Package, string Project, bool PrivateCompile = true, bool Exact = false);

    /// <summary>Packages of a prefix that no project may reference (design D1.2).</summary>
    /// <summary>add-oidc-sign-in shared rules: no project takes its own reference on the JWT library (the OIDC package brings it).</summary>
    private static readonly string[] Never = ["Quartz.Extensions", "System.IdentityModel.Tokens.Jwt"];

    private static readonly Rule[] Allowed =
    [
        new("SqlKata", "Karu.Data.SqlKata"),
        new("Microsoft.Data.Sqlite", "Karu.Data.Sqlite"),
        new("SQLitePCLRaw", "Karu.Data.Sqlite"),
        new("Npgsql", "Karu.Data.PostgreSql"),
        new("Microsoft.Data.SqlClient", "Karu.Data.SqlServer"),
        new("Microsoft.Bcl.Cryptography", "Karu.Data.SqlServer", Exact: true),
        // The runtime host and the development identity server pin the same package to the release that fixes GHSA-jhxf-6qff-p2jg
        // (their csproj comments); nothing references either, so the pin needs no hiding.
        new("Microsoft.Bcl.Cryptography", "Karu.Runtime", PrivateCompile: false, Exact: true),
        new("Microsoft.Bcl.Cryptography", "Karu.DevIdentityServer", PrivateCompile: false, Exact: true),
        // add-jobs-and-escalation D1.17: Karu.Model reads cron expressions with Quartz's own parser (only JobRules.cs does),
        // and hides the package from its dependents. Group 12 adds: new("Quartz", "Karu.Runtime", PrivateCompile: false, Exact: true).
        new("Quartz", "Karu.Model", Exact: true),
        new("Quartz", "Karu.Runtime", PrivateCompile: false, Exact: true),
        // add-oidc-sign-in D11/D1.17: OpenIddict (degraded mode, no store) lives in the development identity server only; nothing
        // references that project but its own test project, so its types need no hiding.
        new("OpenIddict", "Karu.DevIdentityServer", PrivateCompile: false),
        // add-oidc-sign-in D9: the OpenID Connect handler lives in the runtime host only (nothing references the host, so no hiding).
        new("Microsoft.AspNetCore.Authentication.OpenIdConnect", "Karu.Runtime", PrivateCompile: false),
    ];

    [Fact]
    public void Only_the_owning_project_references_each_driver_or_query_library()
    {
        var violations = Violations(Directory.GetFiles(Path.Combine(RepoRoot(), "src"), "*.csproj", SearchOption.AllDirectories));
        Assert.True(violations.Count == 0, "Forbidden package references:\n" + string.Join("\n", violations));
    }

    [Fact]
    public void Only_the_development_identity_server_references_OpenIddict()
    {
        var all = Directory.GetFiles(Path.Combine(RepoRoot(), "src"), "*.csproj", SearchOption.AllDirectories)
            .Concat(Directory.GetFiles(Path.Combine(RepoRoot(), "tests"), "*.csproj", SearchOption.AllDirectories))
            .Concat(Directory.GetFiles(Path.Combine(RepoRoot(), "samples"), "*.csproj", SearchOption.AllDirectories)).ToList();
        var holders = all.Where(f => XDocument.Load(f).Descendants().Any(e => e.Name.LocalName == "PackageReference"
                && ((string?)e.Attribute("Include") ?? "").StartsWith("OpenIddict", StringComparison.OrdinalIgnoreCase)))
            .Select(Path.GetFileNameWithoutExtension).ToList();
        Assert.Equal(["Karu.DevIdentityServer"], holders);
        Assert.Empty(Violations(all));
    }

    [Fact]
    public void Only_the_development_identity_server_tests_reference_the_development_identity_server()
    {
        var all = Directory.GetFiles(RepoRoot(), "*.csproj", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}node_modules{Path.DirectorySeparatorChar}")).ToList();
        var referrers = all.Where(f => XDocument.Load(f).Descendants().Any(e => e.Name.LocalName == "ProjectReference"
                && ((string?)e.Attribute("Include") ?? "").Replace('\\', '/').Contains("Karu.DevIdentityServer", StringComparison.Ordinal)))
            .Select(f => Path.GetRelativePath(RepoRoot(), f).Replace('\\', '/')).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(["tests/Karu.DevIdentityServer.Tests/Karu.DevIdentityServer.Tests.csproj"], referrers);
    }

    [Fact]
    public void Only_the_runtime_references_the_OpenIdConnect_handler()
    {
        var all = Directory.GetFiles(Path.Combine(RepoRoot(), "src"), "*.csproj", SearchOption.AllDirectories)
            .Concat(Directory.GetFiles(Path.Combine(RepoRoot(), "tests"), "*.csproj", SearchOption.AllDirectories))
            .Concat(Directory.GetFiles(Path.Combine(RepoRoot(), "samples"), "*.csproj", SearchOption.AllDirectories)).ToList();
        var holders = all.Where(f => XDocument.Load(f).Descendants().Any(e => e.Name.LocalName == "PackageReference"
                && ((string?)e.Attribute("Include") ?? "").StartsWith("Microsoft.AspNetCore.Authentication.OpenIdConnect", StringComparison.OrdinalIgnoreCase)))
            .Select(Path.GetFileNameWithoutExtension).ToList();
        Assert.Equal(["Karu.Runtime"], holders);
        Assert.Empty(Violations(all));
    }

    [Fact]
    public void No_project_references_the_JWT_library_itself()
    {
        var all = Directory.GetFiles(Path.Combine(RepoRoot(), "src"), "*.csproj", SearchOption.AllDirectories)
            .Concat(Directory.GetFiles(Path.Combine(RepoRoot(), "tests"), "*.csproj", SearchOption.AllDirectories))
            .Concat(Directory.GetFiles(Path.Combine(RepoRoot(), "samples"), "*.csproj", SearchOption.AllDirectories)).ToList();
        Assert.DoesNotContain(all, f => XDocument.Load(f).Descendants().Any(e => e.Name.LocalName == "PackageReference"
            && ((string?)e.Attribute("Include") ?? "").StartsWith("System.IdentityModel.Tokens.Jwt", StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public void Detects_the_OpenIdConnect_handler_in_another_project()
    {
        const string reference = "<PackageReference Include=\"Microsoft.AspNetCore.Authentication.OpenIdConnect\" Version=\"10.0.14\" />";
        var line = Assert.Single(ViolationsOf("Karu.Data", reference));
        Assert.Contains("only Karu.Runtime may", line);
        Assert.Empty(ViolationsOf("Karu.Runtime", reference));
        Assert.Single(ViolationsOf("Karu.Runtime", "<PackageReference Include=\"System.IdentityModel.Tokens.Jwt\" Version=\"8.0.0\" />"));
    }

    [Fact]
    public void Detects_OpenIddict_in_another_project()
    {
        var line = Assert.Single(ViolationsOf("Karu.Runtime", "<PackageReference Include=\"OpenIddict.AspNetCore\" Version=\"7.8.0\" />"));
        Assert.Contains("only Karu.DevIdentityServer may", line);
        Assert.Empty(ViolationsOf("Karu.DevIdentityServer", "<PackageReference Include=\"OpenIddict.AspNetCore\" Version=\"7.8.0\" />"));
    }

    [Fact]
    public void Detects_a_sqlkata_reference_added_to_an_engine_project()
    {
        var line = Assert.Single(ViolationsOf("Karu.Data", """
            <PackageReference Include="Dapper" Version="2.1.89" />
            <PackageReference Include="SqlKata" Version="4.0.1" />
            """));
        Assert.Contains("Karu.Data", line);
        Assert.Contains("SqlKata", line);
    }

    [Fact]
    public void Detects_the_postgresql_driver_added_to_the_sqlite_provider()
    {
        var line = Assert.Single(ViolationsOf("Karu.Data.Sqlite", """
            <PackageReference Include="Microsoft.Data.Sqlite" Version="10.0.14" PrivateAssets="compile" />
            <PackageReference Include="Npgsql" Version="10.0.3" PrivateAssets="compile" />
            """));
        Assert.Contains("Karu.Data.Sqlite", line);
        Assert.Contains("Npgsql", line);
    }

    [Fact]
    public void Detects_the_sqlserver_driver_added_to_the_postgresql_provider()
    {
        var line = Assert.Single(ViolationsOf("Karu.Data.PostgreSql", """
            <PackageReference Include="Npgsql" Version="10.0.3" PrivateAssets="compile" />
            <PackageReference Include="Microsoft.Data.SqlClient" Version="8.0.0" PrivateAssets="compile" />
            """));
        Assert.Contains("Karu.Data.PostgreSql", line);
        Assert.Contains("Microsoft.Data.SqlClient", line);
        Assert.Empty(ViolationsOf("Karu.Data.SqlServer", """
            <PackageReference Include="Microsoft.Data.SqlClient" Version="8.0.0" PrivateAssets="compile" />
            <PackageReference Include="Microsoft.Bcl.Cryptography" Version="10.0.16" PrivateAssets="compile" />
            """));
        Assert.Single(ViolationsOf("Karu.Data.SqlServer", """
            <PackageReference Include="Microsoft.Data.SqlClient" Version="8.0.0" />
            """));
        Assert.Single(ViolationsOf("Karu.Data.SqlKata", """
            <PackageReference Include="Microsoft.Bcl.Cryptography" Version="10.0.16" PrivateAssets="compile" />
            """));
    }

    [Fact]
    public void Detects_an_allowed_reference_without_private_compile_assets()
    {
        var line = Assert.Single(ViolationsOf("Karu.Data.SqlKata", """
            <PackageReference Include="SqlKata" Version="4.0.1" />
            """));
        Assert.Contains("Karu.Data.SqlKata", line);
        Assert.Contains("SqlKata", line);
        Assert.Contains("PrivateAssets", line);
    }

    [Fact]
    public void Quartz_is_allowed_in_the_model_project_with_private_compile_assets()
    {
        Assert.Empty(ViolationsOf("Karu.Model", """
            <PackageReference Include="Quartz" Version="4.7.3" PrivateAssets="compile" />
            """));
        var bare = Assert.Single(ViolationsOf("Karu.Model", """
            <PackageReference Include="Quartz" Version="4.7.3" />
            """));
        Assert.Contains("PrivateAssets", bare);
    }

    [Fact]
    public void Quartz_is_refused_in_other_projects()
    {
        var engine = Assert.Single(ViolationsOf("Karu.Data", """
            <PackageReference Include="Quartz" Version="4.7.3" PrivateAssets="compile" />
            """));
        Assert.Contains("Karu.Data", engine);
        Assert.Contains("only Karu.Model and Karu.Runtime may", engine);
    }

    [Fact]
    public void Quartz_companion_packages_are_refused_everywhere()
    {
        // Design D1.2: Quartz.Extensions.Hosting is empty in 4.x and its 3.x line has a static clock.
        var line = Assert.Single(ViolationsOf("Karu.Model", """
            <PackageReference Include="Quartz.Extensions.Hosting" Version="3.22.10" PrivateAssets="compile" />
            """));
        Assert.Contains("Quartz.Extensions.Hosting", line);
        Assert.Contains("not allowed", line);
    }

    [Fact]
    public void A_second_project_listed_for_a_package_is_allowed_with_its_own_asset_rule()
    {
        // Group 12 added one entry, new("Quartz", "Karu.Runtime", PrivateCompile: false, Exact: true), to Allowed; this exercises
        // exactly that shape with the two rules in place.
        Rule[] rules = [.. Allowed];
        const string bare = """<PackageReference Include="Quartz" Version="4.7.3" />""";
        Assert.Empty(ViolationsOf("Karu.Runtime", bare, rules));
        Assert.Single(ViolationsOf("Karu.Model", bare, rules));          // the model project still hides it
        var other = Assert.Single(ViolationsOf("Karu.Cli", bare, rules));
        Assert.Contains("only Karu.Model and Karu.Runtime may", other);
    }

    [Fact]
    public void Accepts_private_assets_all_or_as_a_child_element()
    {
        Assert.Empty(ViolationsOf("Karu.Data.SqlKata", """
            <PackageReference Include="SqlKata" Version="4.0.1" PrivateAssets="all" />
            """));
        Assert.Empty(ViolationsOf("Karu.Data.Sqlite", """
            <PackageReference Include="Microsoft.Data.Sqlite" Version="10.0.14"><PrivateAssets>compile</PrivateAssets></PackageReference>
            """));
    }

    private static List<string> ViolationsOf(string project, string itemGroup, Rule[]? rules = null)
    {
        var dir = Directory.CreateTempSubdirectory("karu-boundary").FullName;
        try
        {
            var csproj = Path.Combine(dir, project + ".csproj");
            File.WriteAllText(csproj, $"<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup>{itemGroup}</ItemGroup></Project>");
            return Violations([csproj], rules);
        }
        finally { Directory.Delete(dir, true); }
    }

    private static List<string> Violations(IEnumerable<string> csprojFiles, Rule[]? allowed = null)
    {
        var result = new List<string>();
        foreach (var file in csprojFiles)
        {
            var project = Path.GetFileNameWithoutExtension(file);
            foreach (var r in XDocument.Load(file).Descendants().Where(e => e.Name.LocalName == "PackageReference"))
            {
                var name = (string?)r.Attribute("Include") ?? (string?)r.Attribute("Update") ?? "";
                if (Never.Any(n => name.StartsWith(n, StringComparison.OrdinalIgnoreCase)))
                {
                    result.Add($"{project} references {name}, which is not allowed in any project");
                    continue;
                }
                var rules = (allowed ?? Allowed).Where(a => a.Exact
                    ? string.Equals(name, a.Package, StringComparison.OrdinalIgnoreCase)
                    : name.StartsWith(a.Package, StringComparison.OrdinalIgnoreCase)).ToList();
                if (rules.Count == 0) continue;
                var rule = rules.FirstOrDefault(a => string.Equals(a.Project, project, StringComparison.Ordinal));
                if (rule is null)
                    result.Add($"{project} references {name} (only {string.Join(" and ", rules.Select(a => a.Project))} may)");
                else if (rule.PrivateCompile && !HidesCompileAssets(r))
                    result.Add($"{project} references {name} without PrivateAssets=\"compile\" or \"all\"");
            }
        }
        return result;
    }

    private static bool HidesCompileAssets(XElement reference)
    {
        var value = (string?)reference.Attribute("PrivateAssets")
            ?? reference.Elements().FirstOrDefault(e => e.Name.LocalName == "PrivateAssets")?.Value
            ?? "";
        return value.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Any(t => t.Equals("compile", StringComparison.OrdinalIgnoreCase) || t.Equals("all", StringComparison.OrdinalIgnoreCase));
    }
}
