using Karu.Cli;

namespace Karu.Cli.Tests;

[Collection(CliCollection.Name)]
public sealed class ScenarioValidateTests
{
    [Fact]
    public void Validate_reports_the_exact_scenario_typo_without_opening_storage_loading_output_or_building()
    {
        var root = Path.Combine(Path.GetTempPath(), "karu-scenario-validate-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "features", "catalogue"));
        Directory.CreateDirectory(Path.Combine(root, "infra"));
        Directory.CreateDirectory(Path.Combine(root, "data"));
        try
        {
            File.WriteAllText(Path.Combine(root, "app.yaml"), "schemaVersion: 1\nname: Example\nfeatures: [catalogue]\nroles: [Manager]\n");
            File.WriteAllText(Path.Combine(root, "infra", "identity.yaml"), "devIdentity:\n  users:\n    - { name: manager.dev, roles: [Manager] }\n");
            File.WriteAllText(Path.Combine(root, "infra", "datasources.yaml"), "default: { dialect: sqlite, file: data/app.db }\n");
            File.WriteAllText(Path.Combine(root, "features", "catalogue", "catalogue.app.yaml"),
                "entities:\n  Product:\n    fields:\n      sku: { type: string, unique: true }\ncommands:\n  PublishProduct:\n    on: Product\n    input: { sku: { type: string } }\n    sets: { sku: $input.sku }\npermissions:\n  Product: { read: [Manager] }\n  PublishProduct: [Manager]\n");
            var scenario = Path.Combine(root, "features", "catalogue", "catalogue.scenarios.yaml");
            File.WriteAllText(scenario, "scenarios:\n  - name: Example\n    given: {}\n    when: { command: PublshProduct, on: P-1, as: { user: manager.dev } }\n    expect: { Product: [{ sku: P-2 }] }\n");
            var sentinel = Path.Combine(root, "data", "app.db");
            File.WriteAllText(sentinel, "NOT A DATABASE - VALIDATE MUST NOT OPEN THIS");
            var before = File.ReadAllBytes(sentinel);
            var project = Path.Combine(root, "extensions", "Unbuilt", "Unbuilt.csproj");
            Directory.CreateDirectory(Path.GetDirectoryName(project)!);
            File.WriteAllText(project, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();
            Assert.Equal(1, Program.Run(["validate", root], stdout, stderr));
            Assert.Equal("", stderr.ToString());
            Assert.Equal("features/catalogue/catalogue.scenarios.yaml:4:22: error KARU328: scenario 'Example': command 'PublshProduct' was not found in Catalogue; did you mean 'PublishProduct'?" + Environment.NewLine +
                "1 error(s), 0 warning(s)" + Environment.NewLine, stdout.ToString());
            Assert.Equal(before, File.ReadAllBytes(sentinel));
            Assert.False(Directory.Exists(Path.Combine(root, "extensions", "Unbuilt", "bin")));
            Assert.False(Directory.Exists(Path.Combine(root, "extensions", "Unbuilt", "obj")));
            Assert.Equal(["app.db"], Directory.GetFiles(Path.Combine(root, "data")).Select(Path.GetFileName));
            Directory.Delete(Path.Combine(root, "extensions"), true);
            File.WriteAllText(scenario, File.ReadAllText(scenario).Replace("PublshProduct", "PublishProduct"));
            using var valid = new StringWriter();
            Assert.Equal(0, Program.Run(["validate", root], valid, stderr));
            Assert.Equal("model is valid" + Environment.NewLine, valid.ToString());
            Assert.Equal(before, File.ReadAllBytes(sentinel));
        }
        finally { Directory.Delete(root, true); }
    }
}
