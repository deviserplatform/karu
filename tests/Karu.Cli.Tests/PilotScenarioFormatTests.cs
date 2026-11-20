using Karu.Model;
using Karu.Model.Diagnostics;
using Karu.Model.Yaml;
using Newtonsoft.Json.Linq;

namespace Karu.Cli.Tests;

[Collection(CliCollection.Name)]
public sealed class PilotScenarioFormatTests
{
    [Fact]
    public void All_order_examples_have_valid_schema_and_contextual_names_in_a_declaration_projection()
    {
        using var fixture = new ScenarioFixture("command");
        Directory.Delete(Path.Combine(fixture.Root, "features"), true);
        fixture.Write("app.yaml", "schemaVersion: 1\nname: pilot\nfeatures: [catalogue, customers, orders]\nroles: [Sales, Warehouse, Support, Manager, Finance, Admin]\n");
        var pilot = Path.Combine(ScenarioFixture.Repository(), "docs/design/pilot-model");
        foreach (var feature in new[] { "catalogue", "customers", "orders" })
        {
            var diagnostics = new List<Diagnostic>();
            var file = YamlTreeLoader.Load(Path.Combine(pilot, $"features/{feature}/{feature}.app.yaml"), feature, diagnostics);
            Assert.Empty(diagnostics);
            var declarations = (JObject)file.Json!;
            // Retain actual declaration names and field definitions, without the full pilot's unbuilt ports,
            // reports, events, UI, provider settings or extension execution.
            var keep = new[] { "entities", "valueObjects", "stateMachines", "contracts", "commands", "approvals", "permissions" };
            foreach (var property in declarations.Properties().ToArray())
                if (!keep.Contains(property.Name)) property.Remove();
            var entities = (JObject)declarations["entities"]!;
            foreach (var entity in entities.Properties())
            {
                ((JObject)entity.Value).Remove("audit");
                foreach (var field in ((JObject)entity.Value["fields"]!).Properties())
                {
                    ((JObject)field.Value).Remove("pattern");
                    if ((string?)field.Value["type"] != "enum") ((JObject)field.Value).Remove("default");
                }
            }
            var commands = declarations["commands"] as JObject;
            foreach (var command in commands?.Properties() ?? [])
            {
                ((JObject)command.Value).Remove("emits");
                ((JObject)command.Value).Remove("handler");
            }
            var names = entities.Properties().Select(p => p.Name).Concat(commands?.Properties().Select(p => p.Name) ?? []).ToHashSet();
            foreach (var entity in entities.Properties())
                if (entity.Value["children"] is JObject children)
                    foreach (var child in children.Properties())
                        names.Remove((child.Value is JValue ? (string?)child.Value : (string?)child.Value["entity"])
                            ?? throw new InvalidOperationException("Pilot child has no entity name."));
            if (declarations["permissions"] is JObject permissions)
                foreach (var permission in permissions.Properties().ToArray())
                    if (!names.Contains(permission.Name)) permission.Remove();
            if (feature == "orders")
            {
                var contracts = (JObject)declarations["contracts"]!;
                foreach (var contract in contracts.Properties().ToArray())
                    if ((string?)contract.Value["kind"] == "commandHandler") contract.Remove();
                foreach (var step in declarations["approvals"]!["OrderApproval"]!["steps"]!.Cast<JObject>())
                {
                    step.Remove("escalate");
                    if (step["when"] is JObject condition) condition["value"] = 5000;
                }
            }
            fixture.Write($"features/{feature}/{feature}.app.yaml", declarations.ToString());
        }
        var identity = YamlTreeLoader.Load(Path.Combine(pilot, "infra/identity.yaml"), "identity", []);
        fixture.Write("infra/identity.yaml", new JObject { ["devIdentity"] = identity.Json!["devIdentity"]!.DeepClone() }.ToString());
        var examples = File.ReadAllText(Path.Combine(pilot, "features/orders/orders.scenarios.yaml"));
        fixture.Write("features/orders/orders.scenarios.yaml", examples);
        var loaded = ModelLoader.Load(fixture.Root);
        Assert.Empty(loaded.Diagnostics);
        var projected = MetamodelBuilder.Build(loaded);
        Assert.Empty(projected.Diagnostics);
        foreach (var (entity, field) in new[] { ("Customers.Customer", "number"), ("Catalogue.Brand", "name"),
            ("Catalogue.Category", "name"), ("Catalogue.Product", "sku"), ("Orders.Order", "number") })
            Assert.True(projected.Model!.FindEntity(entity)!.Field(field)!.Unique, entity + "." + field + " is a declared selector key");
        var cases = loaded.Features.Single(f => f.Folder == "orders").ScenarioSuite!.Cases;
        Assert.Equal(8, cases.Count);
        Assert.Contains(cases, c => c.Name == "A rejection ends the approval and passes the comment on");
        Assert.Contains(cases, c => c.Name == "Only Draft orders can be deleted, and delete is soft");
        // Prove this is contextual validation, not merely parsing the document.
        fixture.Write("features/orders/orders.scenarios.yaml", examples.Replace("step: Finance", "step: Financ"));
        Assert.Contains(ModelLoader.Load(fixture.Root).Diagnostics, d => d.Code == "KARU328" && d.Message.Contains("Financ"));
        Assert.False(Directory.Exists(Path.Combine(fixture.Root, "extensions/Orders.Extensions/bin")));
    }
}
