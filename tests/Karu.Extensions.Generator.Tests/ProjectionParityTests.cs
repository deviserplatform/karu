using System.Reflection;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using Karu.Model.Diagnostics;
using Microsoft.CodeAnalysis;

namespace Karu.Extensions.Generator.Tests;

public class ProjectionParityTests
{
    [Fact]
    public void Entity_command_and_event_views_match_runtime_SchemaMap_names_types_and_values()
    {
        var kinds = new[] { ("text", FieldType.String), ("count", FieldType.Int), ("price", FieldType.Decimal),
            ("enabled", FieldType.Bool), ("day", FieldType.Date), ("at", FieldType.DateTime), ("state", FieldType.Enum), ("parent", FieldType.Ref) };
        FieldDef Field(string name, FieldType type) => new(name, type, type == FieldType.Ref ? Naming.ReferenceColumn(name) : Naming.Column(name),
            Label.ForField("catalogue", "Product", name), required: name == "price", enumValues: type == FieldType.Enum ? ["Active"] : [],
            target: type == FieldType.Ref ? new ReferenceTarget("Catalogue.Product", "catalogue_product") : null);
        var fields = kinds.Select(f => Field(f.Item1, f.Item2)).ToArray();
        var entity = new EntityDef("catalogue", "Product", fields);
        var command = new CommandDef("EditProduct", "catalogue", "Catalogue.Product", CommandKind.Custom, null, null, fields, [], [], handler: "Catalogue.Edit");
        var standard = new CommandDef("SaveProduct", "catalogue", "Catalogue.Product", CommandKind.Update, null, null, [], [], [], handler: "Catalogue.Edit");
        var declaration = new EventDef("Changed", "catalogue", kinds.Take(6).Select(f => new EventFieldDef(f.Item1, f.Item2)).ToArray());
        var fieldYaml = string.Join("\n", kinds.Select(f => "      " + f.Item1 + ": {" + (f.Item2 == FieldType.Ref ? "ref: Product"
            : "type: " + f.Item2.ToString().ToLowerInvariant() + (f.Item2 == FieldType.Enum ? ", values: [Active]" : "")) + (f.Item1 == "price" ? ", required: true" : "") + "}"));
        var yaml = "entities:\n  Product:\n    fields:\n" + fieldYaml + "\ncommands:\n  EditProduct:\n    on: Product\n    handler: Edit\n    input:\n" + fieldYaml
            + "\n  SaveProduct: {on: Product, kind: update, handler: Edit}\ncontracts: {Edit: {kind: commandHandler, input: Product}}\nevents:\n  Changed:\n    fields:\n"
            + string.Join("\n", kinds.Take(6).Select(f => "      " + f.Item1 + ": " + f.Item2.ToString().ToLowerInvariant()));
        var (driver, compilation) = GeneratorTest.Run(yaml);
        GeneratorTest.Success(driver, compilation);
        var values = new Dictionary<string, object?> { ["text"] = "sample", ["count"] = 7, ["price"] = 1299.123456789012345678m, ["enabled"] = true,
            ["day"] = new DateOnly(2026, 1, 2), ["at"] = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc), ["state"] = "Active", ["parent"] = new RecordRef(3, "Parent") };
        GeneratorTest.InAssembly(compilation, assembly =>
        {
            Check(assembly.GetType("Karu.Generated.Catalogue.Product")!, SchemaMap.Entity(entity), EntityRecord.Create(SchemaMap.Entity(entity), values), entityView: true);
            Check(assembly.GetType("Karu.Generated.Catalogue.EditProductInput")!, SchemaMap.CommandInput(command), EntityRecord.Create(SchemaMap.CommandInput(command), values));
            Check(assembly.GetType("Karu.Generated.Catalogue.SaveProductInput")!, SchemaMap.CommandInput(standard), EntityRecord.Create(SchemaMap.CommandInput(standard), new Dictionary<string, object?>()));
            var eventValues = values.Where(p => kinds.Take(6).Any(f => f.Item1 == p.Key)).ToDictionary();
            Check(assembly.GetType("Karu.Generated.Catalogue.ChangedEvent")!, SchemaMap.Event(declaration), EventRecord.Create(SchemaMap.Event(declaration), "Catalogue.Product", 7, eventValues));
            return true;
        });

        void Check(Type view, EntitySchema schema, object record, bool entityView = false)
        {
            var constants = view.GetNestedType("Fields")!.GetFields(BindingFlags.Public | BindingFlags.Static);
            var businessFields = schema.Fields.Where(f => f.Kind != FieldKind.Id).ToArray();
            Assert.Equal(businessFields.Select(f => f.Name), constants.Select(f => (string)f.GetRawConstantValue()!));
            var wrapped = view.GetMethod("Wrap")!.Invoke(null, [record])!;
            Assert.Same(record, view.GetProperty("Record")!.GetValue(wrapped));
            var identity = entityView ? "EntityName" : record is EventRecord ? "EventName" : "CommandName";
            Assert.Equal(schema.QualifiedName, view.GetField(identity)!.GetRawConstantValue());
            Assert.Null(view.GetProperty("DeletedAt"));
            Assert.Equal(entityView, view.GetProperty("Id") != null);
            foreach (var field in businessFields)
            {
                var property = view.GetProperty(char.ToUpperInvariant(field.Name[0]) + field.Name[1..])!;
                var actualType = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
                var expectedType = field.Kind switch { FieldKind.String => typeof(string), FieldKind.Int => typeof(int), FieldKind.Decimal => typeof(decimal),
                    FieldKind.Bool => typeof(bool), FieldKind.Date => typeof(DateOnly), FieldKind.DateTime => typeof(DateTime), FieldKind.Ref => typeof(RecordRef), _ => null };
                if (field.Kind == FieldKind.Enum) Assert.True(actualType.IsEnum);
                else Assert.Equal(expectedType, actualType);
                var value = property.GetValue(wrapped);
                if (field.Kind == FieldKind.Enum) Assert.Equal(values[field.Name], value!.ToString());
                else Assert.Equal(values[field.Name], value);
            }
        }
    }

    [Fact]
    public void Handler_contracts_collect_commands_from_other_supplied_features()
    {
        var catalogue = new ModelText("/catalogue.app.yaml", "entities: {Product: {}}\ncontracts: {Apply: {kind: commandHandler, input: Product}}");
        var orders = new ModelText("/orders.app.yaml", "commands: {Change: {on: Catalogue.Product, handler: Catalogue.Apply, input: {count: {type: int}}}}");
        var driver = GeneratorTest.Driver(catalogue, orders).RunGeneratorsAndUpdateCompilation(GeneratorTest.Compilation("""
            public sealed class Implementation : Karu.Generated.Catalogue.ApplyCommandHandler
            {
                public override Karu.Extensions.Sdk.HandlerResult Handle(Karu.Generated.Catalogue.Product p, Karu.Generated.Orders.ChangeInput input) => Karu.Extensions.Sdk.HandlerResult.Ok;
            }
            """), out var compilation, out _);
        GeneratorTest.Success(driver, compilation);
    }

    [Theory]
    [InlineData("commands: {Change: {on: Product, handler: Missing}}")]
    [InlineData("commands: {Change: {on: Other, handler: Apply}}")]
    [InlineData("commands: {Change: {on: Missing}}")]
    [InlineData("commands: {Change: {on: Product, kind: custom}}")]
    [InlineData("commands: {Change: {on: Product, kind: update, input: {value: {type: int}}}}")]
    [InlineData("commands: {Change: {on: Product, input: {value: Missing}}}")]
    [InlineData("commands: {Change: {on: Product, input: {value: 3}}}")]
    [InlineData("events: {Changed: {fields: {value: {type: int}}}}")]
    [InlineData("events: {Changed: {fields: {value: enum}}}")]
    public void Unsupported_handler_event_and_command_shapes_fail_without_generator_crashes(string declarations)
    {
        var yaml = "entities: {Product: {}, Other: {}}\ncontracts: {Apply: {kind: commandHandler, input: Product}}\n" + declarations;
        var (driver, _) = GeneratorTest.Run(yaml);
        Assert.Contains(driver.GetRunResult().Diagnostics, d => d.Id == "KARUG002");
        Assert.DoesNotContain(driver.GetRunResult().Diagnostics, d => d.Id == "CS8785");
    }

    [Theory]
    [InlineData("record")]
    [InlineData("fields")]
    [InlineData("commandName")]
    [InlineData("wrap")]
    public void Command_input_infrastructure_collisions_are_generator_errors(string field)
    {
        var (driver, _) = GeneratorTest.Run("entities: {Product: {}}\ncommands: {Change: {on: Product, input: {" + field + ": {type: string}}}}");
        Assert.Contains(driver.GetRunResult().Diagnostics, d => d.Id == "KARUG003");
        Assert.DoesNotContain(driver.GetRunResult().Diagnostics, d => d.Id == "CS8785");
    }

    // --- parity with the model builder (task 10.2, design D7 and D13) ---

    const string AllForms = """
        entities:
          Plain:
            fields:
              name: { type: string, max: 40 }
          IntId:
            id: int
            fields:
              name: { type: string, max: 40 }
          IntMap:
            id: { type: int }
            fields:
              name: { type: string, max: 40 }
          Shipper:
            id: uuid
            fields:
              name: { type: string, max: 40 }
          UuidMap:
            id: { type: uuid }
            fields:
              name: { type: string, max: 40 }
          Voucher:
            id: { type: uuid, assigned: true }
            fields:
              name: { type: string, max: 40 }
          Region:
            id: { type: int, assigned: true }
            fields:
              name: { type: string, max: 40 }
          Territory:
            id: { type: string, assigned: true, max: 20 }
            fields:
              name: { type: string, max: 40 }
          Order:
            fields:
              plain: { ref: Plain }
              intId: { ref: IntId }
              shipper: { ref: Shipper }
              voucher: { ref: Voucher }
              region: { ref: Region }
              territory: { ref: Territory }
        contracts:
          Work:
            kind: commandHandler
            input: Plain
            data: { creates: [Plain, IntId, IntMap, Shipper, UuidMap, Voucher, Region, Territory, Order] }
        commands:
          Go: { on: Plain, handler: Work }
        """;

    [Fact]
    public void The_projection_and_the_model_builder_give_every_id_form_the_same_key_type_and_assignment()
    {
        var root = Path.Combine(Path.GetTempPath(), "karu-gen-keys-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "infra"));
        Directory.CreateDirectory(Path.Combine(root, "features", "shop"));
        AppModel model;
        try
        {
            File.WriteAllText(Path.Combine(root, "app.yaml"), "schemaVersion: 1\nname: shop\nfeatures: [shop]\n");
            File.WriteAllText(Path.Combine(root, "infra/datasources.yaml"), "default: { dialect: sqlite, file: data/shop.db }\n");
            File.WriteAllText(Path.Combine(root, "features/shop/shop.app.yaml"), AllForms);
            var built = Karu.Model.MetamodelBuilder.Build(root);
            Assert.True(built.Model != null, string.Join("\n", built.Diagnostics));
            Assert.DoesNotContain(built.Diagnostics, d => d.Severity == Severity.Error);
            model = built.Model!;
        }
        finally { Directory.Delete(root, true); }

        var assembly = RecordKeyGenerationTests.Compile(AllForms, "");
        var data = RecordKeyGenerationTests.View(assembly, "Shop", "ShopData");
        Assert.Equal(9, model.Entities.Count());
        foreach (var entity in model.Entities)
        {
            var name = entity.Name;
            var view = RecordKeyGenerationTests.View(assembly, "Shop", name);
            var values = RecordKeyGenerationTests.View(assembly, "Shop", name + "Values");
            var expectedKey = entity.Key.Type == KeyType.Int ? "System.Int64" : RecordKeyGenerationTests.RecordKeyName;
            // Same key type: Id exists for int keys only, and typed Create and references use the matching id type.
            Assert.Equal(entity.Key.Type == KeyType.Int, view.GetProperty("Id") != null);
            Assert.Equal(expectedKey, RecordKeyGenerationTests.Show(data.GetMethod("Create" + name)!.ReturnType));
            foreach (var other in model.Entities.SelectMany(e => e.Fields).Where(f => f.Type == FieldType.Ref && f.Target!.QualifiedName == entity.QualifiedName))
            {
                Assert.Equal(entity.Key.Type, other.Target!.KeyType);
                var owner = model.Entities.Single(e => e.Fields.Contains(other));
                Assert.Equal(expectedKey, RecordKeyGenerationTests.Show(RecordKeyGenerationTests.View(assembly, "Shop", owner.Name + "Values").GetProperty(char.ToUpperInvariant(other.Name[0]) + other.Name[1..])!.PropertyType));
            }
            // Same assignment: an assigned key is a required Id of the write, a generated one is not accepted.
            var id = values.GetProperty("Id");
            Assert.Equal(entity.Key.Assigned, id != null);
            if (id != null) Assert.Equal(expectedKey, RecordKeyGenerationTests.Show(id.PropertyType));
        }
        Assert.Equal(["Region", "Territory", "Voucher"], model.Entities.Where(e => e.Key.Assigned).Select(e => e.Name).OrderBy(n => n, StringComparer.Ordinal));
    }
}
