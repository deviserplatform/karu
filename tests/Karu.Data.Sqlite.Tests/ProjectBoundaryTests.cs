using System.Xml.Linq;
using static Karu.Data.Sqlite.Tests.TestSupport;

namespace Karu.Data.Sqlite.Tests;

/// <summary>Design §5: only Karu.Data.Sqlite may reference the SQLite driver or the query library.</summary>
public class ProjectBoundaryTests
{
    private static readonly string[] Forbidden = ["SqlKata", "Microsoft.Data.Sqlite", "SQLitePCLRaw"];

    [Fact]
    public void Only_the_sqlite_provider_references_driver_or_query_library()
    {
        var violations = Violations(Directory.GetFiles(Path.Combine(RepoRoot(), "src"), "*.csproj", SearchOption.AllDirectories));
        Assert.True(violations.Count == 0, "Forbidden package references:\n" + string.Join("\n", violations));
    }

    [Fact]
    public void Detects_a_sqlkata_reference_added_to_an_engine_project()
    {
        var dir = Directory.CreateTempSubdirectory("karu-boundary").FullName;
        try
        {
            var csproj = Path.Combine(dir, "Karu.Data.csproj");
            File.WriteAllText(csproj, """
                <Project Sdk="Microsoft.NET.Sdk"><ItemGroup>
                  <PackageReference Include="Dapper" Version="2.1.89" />
                  <PackageReference Include="SqlKata" Version="4.0.1" />
                </ItemGroup></Project>
                """);
            var v = Violations([csproj]);
            var line = Assert.Single(v);
            Assert.Contains("Karu.Data", line);
            Assert.Contains("SqlKata", line);
        }
        finally { Directory.Delete(dir, true); }
    }

    private static List<string> Violations(IEnumerable<string> csprojFiles) =>
        csprojFiles
            .Where(f => Path.GetFileNameWithoutExtension(f) != "Karu.Data.Sqlite")
            .SelectMany(f => XDocument.Load(f).Descendants("PackageReference")
                .Select(r => (string?)r.Attribute("Include") ?? (string?)r.Attribute("Update") ?? "")
                .Where(n => Forbidden.Any(p => n.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
                .Select(n => $"{Path.GetFileNameWithoutExtension(f)} references {n}"))
            .ToList();
}
