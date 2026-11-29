using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

public sealed class HandlerDataRuleTests
{
    static IReadOnlyList<Diagnostic> Check(string capability, string kind = "commandHandler", string select = "id")
    {
        var root = Path.Combine(Path.GetTempPath(), "karu-handler-model-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "features/shop"));
        Directory.CreateDirectory(Path.Combine(root, "infra"));
        try
        {
            File.WriteAllText(Path.Combine(root, "app.yaml"), "schemaVersion: 1\nname: shop\nfeatures: [shop]\n");
            File.WriteAllText(Path.Combine(root, "infra/datasources.yaml"), "default: { dialect: sqlite, file: data/shop.db }\n");
            File.WriteAllText(Path.Combine(root, "features/shop/shop.app.yaml"), $$"""
                entities:
                  Item:
                    fields:
                      name: { type: string }
                queries:
                  Items: { from: Item, select: [{{select}}] }
                contracts:
                  Work:
                    kind: {{kind}}
                    input: Item
                    data: {{capability}}
                commands:
                  RunWork: { on: Item, handler: Work }
                """);
            return ModelLoader.Load(root).Diagnostics;
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Valid_data_capabilities_load() => Assert.DoesNotContain(Check("{ queries: [Items], creates: [Item], commands: [RunWork] }"), d => d.Severity == Severity.Error);

    [Theory]
    [InlineData("{ queries: [Missing] }")]
    [InlineData("{ creates: [Missing] }")]
    [InlineData("{ commands: [Missing] }")]
    public void Missing_targets_are_diagnosed(string data) => Assert.Contains(Check(data), d => d.Code == Codes.ContractShape && d.Message.Contains("Unknown data"));

    [Fact]
    public void Non_handler_data_is_diagnosed() => Assert.Contains(Check("{ queries: [Items] }", "rule"), d => d.Message.Contains("Only command handlers declare data"));

    [Fact]
    public void Data_queries_must_select_source_id() => Assert.Contains(Check("{ queries: [Items] }", select: "name"), d => d.Message.Contains("selecting id"));
}
