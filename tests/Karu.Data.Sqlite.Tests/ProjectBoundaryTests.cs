using System.Xml.Linq;
using static Karu.Data.Sqlite.Tests.TestSupport;

namespace Karu.Data.Sqlite.Tests;

/// <summary>
/// Design D1: each driver and the query library may be referenced by exactly one production project, and only with
/// <c>PrivateAssets="compile"</c> (or <c>all</c>), so their types are not usable by projects that reference it.
/// </summary>
public class ProjectBoundaryTests
{
    /// <summary>Package prefix → the only project allowed to reference it.</summary>
    private static readonly (string Package, string Project)[] Allowed =
    [
        ("SqlKata", "Karu.Data.SqlKata"),
        ("Microsoft.Data.Sqlite", "Karu.Data.Sqlite"),
        ("SQLitePCLRaw", "Karu.Data.Sqlite"),
        ("Npgsql", "Karu.Data.PostgreSql"),
    ];

    [Fact]
    public void Only_the_owning_project_references_each_driver_or_query_library()
    {
        var violations = Violations(Directory.GetFiles(Path.Combine(RepoRoot(), "src"), "*.csproj", SearchOption.AllDirectories));
        Assert.True(violations.Count == 0, "Forbidden package references:\n" + string.Join("\n", violations));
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
    public void Accepts_private_assets_all_or_as_a_child_element()
    {
        Assert.Empty(ViolationsOf("Karu.Data.SqlKata", """
            <PackageReference Include="SqlKata" Version="4.0.1" PrivateAssets="all" />
            """));
        Assert.Empty(ViolationsOf("Karu.Data.Sqlite", """
            <PackageReference Include="Microsoft.Data.Sqlite" Version="10.0.14"><PrivateAssets>compile</PrivateAssets></PackageReference>
            """));
    }

    private static List<string> ViolationsOf(string project, string itemGroup)
    {
        var dir = Directory.CreateTempSubdirectory("karu-boundary").FullName;
        try
        {
            var csproj = Path.Combine(dir, project + ".csproj");
            File.WriteAllText(csproj, $"<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup>{itemGroup}</ItemGroup></Project>");
            return Violations([csproj]);
        }
        finally { Directory.Delete(dir, true); }
    }

    private static List<string> Violations(IEnumerable<string> csprojFiles)
    {
        var result = new List<string>();
        foreach (var file in csprojFiles)
        {
            var project = Path.GetFileNameWithoutExtension(file);
            foreach (var r in XDocument.Load(file).Descendants().Where(e => e.Name.LocalName == "PackageReference"))
            {
                var name = (string?)r.Attribute("Include") ?? (string?)r.Attribute("Update") ?? "";
                var rule = Allowed.FirstOrDefault(a => name.StartsWith(a.Package, StringComparison.OrdinalIgnoreCase));
                if (rule.Package is null) continue;
                if (!string.Equals(rule.Project, project, StringComparison.Ordinal))
                    result.Add($"{project} references {name} (only {rule.Project} may)");
                else if (!HidesCompileAssets(r))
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
