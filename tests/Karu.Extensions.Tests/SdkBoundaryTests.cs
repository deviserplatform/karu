using System.Xml.Linq;

namespace Karu.Extensions.Tests;

public class SdkBoundaryTests
{
    static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Karu.slnx not found above " + AppContext.BaseDirectory);
    }

    /// <summary>Every package, project or assembly reference in a project file, as "Element Include".</summary>
    static List<string> References(string csprojXml) =>
        XDocument.Parse(csprojXml).Descendants()
            .Where(e => e.Name.LocalName is "PackageReference" or "ProjectReference" or "Reference" or "FrameworkReference")
            .Select(e => $"{e.Name.LocalName} {(string?)e.Attribute("Include") ?? (string?)e.Attribute("Update")}")
            .ToList();

    [Fact]
    public void SdkProjectReferencesNothing()
    {
        var csproj = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Karu.Extensions.Sdk", "Karu.Extensions.Sdk.csproj"));
        Assert.Empty(References(csproj));
        Assert.Contains("Sdk=\"Microsoft.NET.Sdk\"", csproj);
    }

    [Fact]
    public void PlantedReferencesAreCaught()
    {
        const string planted = """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup>
                <PackageReference Include="Newtonsoft.Json" Version="13.0.3" />
                <ProjectReference Include="..\Karu.Metamodel\Karu.Metamodel.csproj" />
              </ItemGroup>
            </Project>
            """;
        Assert.Equal(["PackageReference Newtonsoft.Json", @"ProjectReference ..\Karu.Metamodel\Karu.Metamodel.csproj"], References(planted));
    }

    [Fact]
    public void HostProjectReferencesOnlySdkAndMetamodel()
    {
        var csproj = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Karu.Extensions", "Karu.Extensions.csproj"));
        Assert.Equal(
            [@"ProjectReference ..\Karu.Extensions.Sdk\Karu.Extensions.Sdk.csproj", @"ProjectReference ..\Karu.Metamodel\Karu.Metamodel.csproj"],
            References(csproj));
    }

    [Fact]
    public void SdkAssemblyReferencesOnlyTheSharedFramework()
    {
        var refs = typeof(Karu.Extensions.Sdk.EntityRecord).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToList();
        Assert.All(refs, name => Assert.True(name.StartsWith("System", StringComparison.Ordinal) || name == "netstandard", name));
    }
}
