using System.Text.Json;
using Karu.Cli;
using Karu.Data.Providers;
using Karu.Model;

namespace Karu.Cli.Tests;

[Collection(CliCollection.Name)]
public class SystemUiCommandTests
{
    private static string Model(bool accessChecks)
    {
        var folder = Path.Combine(Path.GetTempPath(), "karu-cli-system-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(folder, "features", "catalogue"));
        Directory.CreateDirectory(Path.Combine(folder, "infra"));
        File.WriteAllText(Path.Combine(folder, "app.yaml"),
            "schemaVersion: 1\nname: system-preview\nlabel: System preview\nfeatures: [catalogue]\n" + (accessChecks ? "roles: [Admin]\n" : ""));
        File.WriteAllText(Path.Combine(folder, "infra", "datasources.yaml"), "default: { dialect: sqlite, file: data/test.db }\n");
        if (accessChecks)
            File.WriteAllText(Path.Combine(folder, "infra", "identity.yaml"), "devIdentity:\n  users:\n    - { name: admin.dev, roles: [Admin] }\n");
        File.WriteAllText(Path.Combine(folder, "features", "catalogue", "catalogue.app.yaml"), """
        entities:
          Product:
            fields:
              name: { type: string, required: true }
        commands:
          SystemFinish: { on: Product, input: { name: { type: string } }, sets: { name: $input.name } }
          RenameProduct: { on: Product, input: { name: { type: string } }, sets: { name: $input.name } }
        permissions:
          SystemFinish: [System]
        """ + (accessChecks ? """

          Product: { read: [Admin], create: [Admin], update: [Admin], delete: [Admin] }
          RenameProduct: [Admin]
        """ : "") + "\n");
        return folder;
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void Preview_without_user_never_shows_System_commands(bool accessChecks, bool featureOnly)
    {
        var folder = Model(accessChecks);
        try
        {
            var build = MetamodelBuilder.Build(folder, DataSources.Known);
            Assert.False(build.HasErrors, string.Join("\n", build.Diagnostics));
            var command = build.Model!.FindCommand("catalogue", "SystemFinish")!;
            Assert.True(command.SystemOnly);
            Assert.Empty(command.Roles);
            var output = new StringWriter();
            var error = new StringWriter();
            var code = Program.Run(featureOnly ? ["ui", folder, "catalogue"] : ["ui", folder], output, error);
            Assert.True(code == 0, error.ToString());
            using var json = JsonDocument.Parse(output.ToString());
            var pages = json.RootElement.GetProperty("pages").EnumerateArray().ToArray();
            Assert.Contains(pages, p => p.GetProperty("name").GetString() == "ProductCreate");
            foreach (var name in new[] { "ProductList", "ProductDetail" })
            {
                var page = Assert.Single(pages, p => p.GetProperty("name").GetString() == name);
                Assert.Equal(new[] { "update", "delete", "RenameProduct" },
                    page.GetProperty("recordActions").EnumerateArray().Select(a => a.GetProperty("name").GetString()));
            }
        }
        finally { Directory.Delete(folder, true); }
    }
}
