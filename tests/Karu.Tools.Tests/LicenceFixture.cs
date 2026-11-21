using System.Text;
using System.Text.Json;

namespace Karu.Tools.Tests;

/// <summary>A generated solution, NuGet package cache and web/node_modules tree in a per-test temp directory.</summary>
public sealed class LicenceFixture : IDisposable
{
    public const string DefaultAllow = "MIT\nApache-2.0\nBSD-3-Clause\nISC\n";

    public string Root { get; } = Path.Combine(Path.GetTempPath(), "karu-licence-" + Guid.NewGuid().ToString("N"));
    public string AllowFile => Path.Combine(Root, "allow.txt");
    public string PackageCache => Path.Combine(Root, "pkgs");
    readonly List<string> projects = [];

    public LicenceFixture(string allow = DefaultAllow)
    {
        Directory.CreateDirectory(Path.Combine(Root, "web", "node_modules"));
        Directory.CreateDirectory(PackageCache);
        Allow(allow);
        WriteSolution();
    }

    public void Allow(string text) => File.WriteAllText(AllowFile, text);

    /// <summary>A project with restore output. <paramref name="packages"/> are "Name/Version" keys, <paramref name="projectReferences"/> relative project paths.</summary>
    public void Project(string name, string[]? packages = null, string[]? projectReferences = null, bool restored = true)
    {
        var dir = Path.Combine(Root, "src", name);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, name + ".csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\" />");
        projects.Add($"src/{name}/{name}.csproj");
        WriteSolution();
        if (!restored) return;
        var libraries = new Dictionary<string, object>();
        foreach (var key in packages ?? [])
            libraries[key] = new { type = "package", path = key.ToLowerInvariant() };
        foreach (var reference in projectReferences ?? [])
            libraries[Path.GetFileNameWithoutExtension(reference) + "/1.0.0"] = new { type = "project", path = reference };
        var assets = new { version = 3, libraries, packageFolders = new Dictionary<string, object> { [PackageCache] = new { } } };
        Directory.CreateDirectory(Path.Combine(dir, "obj"));
        File.WriteAllText(Path.Combine(dir, "obj", "project.assets.json"), JsonSerializer.Serialize(assets));
    }

    /// <summary>A package in the fake cache. <paramref name="licenceXml"/> is the inner XML of the nuspec metadata element after the id.</summary>
    public void Package(string name, string version, string licenceXml = "")
    {
        var dir = Path.Combine(PackageCache, name.ToLowerInvariant(), version);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, name.ToLowerInvariant() + ".nuspec"),
            $"<?xml version=\"1.0\"?><package xmlns=\"http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd\"><metadata><id>{name}</id><version>{version}</version>{licenceXml}</metadata></package>");
    }

    public void PackageWithExpression(string name, string version, string expression) =>
        Package(name, version, $"<license type=\"expression\">{expression}</license>");

    /// <summary>An npm package at <paramref name="relativePath"/> under web/node_modules (may be nested); <paramref name="licenceJson"/> is a raw JSON member such as <c>"licenses":[...]</c>, or null for none.</summary>
    public void NpmRaw(string relativePath, string name, string version, string? licenceJson)
    {
        var dir = Path.Combine(Root, "web", "node_modules", relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(dir);
        var json = new StringBuilder($"{{\"name\":\"{name}\",\"version\":\"{version}\"");
        if (licenceJson != null) json.Append(',').Append(licenceJson);
        json.Append('}');
        File.WriteAllText(Path.Combine(dir, "package.json"), json.ToString());
    }

    public void Npm(string relativePath, string name, string version, string licence) =>
        NpmRaw(relativePath, name, version, "\"license\":" + JsonSerializer.Serialize(licence));

    public ToolResult Run(params string[] extra) =>
        ToolRunner.Run("licence-check", [.. new[] { "--root", Root, "--allow", AllowFile }, .. extra]);

    void WriteSolution()
    {
        var xml = "<Solution>\n  <Folder Name=\"/src/\">\n" +
            string.Concat(projects.Select(p => $"    <Project Path=\"{p}\" />\n")) + "  </Folder>\n</Solution>\n";
        File.WriteAllText(Path.Combine(Root, "Karu.slnx"), xml);
    }

    public void Dispose()
    {
        if (Directory.Exists(Root)) Directory.Delete(Root, true);
    }
}
