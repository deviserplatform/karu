using System.Reflection;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using Karu.Model.Diagnostics;
using Microsoft.CodeAnalysis;

namespace Karu.Extensions.Generator.Tests;

/// <summary>Typed views and handler data over uuid and string keys (add-record-keys group 10, design D13): <c>Key</c> on every
/// entity view, <c>Id</c> and <c>long</c> ids only for int keys, <c>RecordKey</c> write types for non-int targets, and the
/// collision rule that never turns an existing model into an error.</summary>
public sealed class RecordKeyGenerationTests
{
    internal const string RecordKeyName = "Karu.Extensions.Sdk.RecordKey";

    /// <summary>An int, a uuid and an assigned-string entity, references to each of them, and events.</summary>
    const string Shop = """
        entities:
          Note:
            fields:
              title: { type: string }
              doc: { ref: Doc }
              code: { ref: Code }
              parent: { ref: Note }
          Doc:
            id: uuid
            fields:
              title: { type: string }
              note: { ref: Note }
              sibling: { ref: Doc }
          Code:
            id: { type: string, assigned: true, max: 20 }
            fields:
              label: { type: string }
        events:
          Changed: { fields: { what: string } }
        queries:
          NotesOf:
            from: Note
            select: [id]
            params:
              doc: { ref: Doc, required: true }
              parent: { ref: Note }
              code: { ref: Code }
        contracts:
          WorkNote: { kind: commandHandler, input: Note, data: { queries: [NotesOf], creates: [Note, Doc, Code], commands: [Touch, TouchDoc, TouchCode] } }
          WorkDoc: { kind: commandHandler, input: Doc }
          WorkCode: { kind: commandHandler, input: Code }
        commands:
          Touch: { on: Note, handler: WorkNote }
          TouchDoc: { on: Doc, handler: WorkDoc }
          TouchCode: { on: Code, handler: WorkCode }
        """;

    internal static Assembly Compile(string yaml, string source) => Compile(yaml, source, out _);

    static Assembly Compile(string yaml, string source, out Compilation compilation, string path = "/models/shop.app.yaml")
    {
        var (driver, built) = GeneratorTest.Run(yaml, source, path);
        GeneratorTest.Success(driver, built);
        compilation = built;
        using var stream = new MemoryStream();
        Assert.True(built.Emit(stream).Success);
        return System.Runtime.Loader.AssemblyLoadContext.Default.LoadFromStream(new MemoryStream(stream.ToArray()));
    }

    internal static Type View(Assembly assembly, string feature, string name) => assembly.GetType("Karu.Generated." + feature + "." + name, throwOnError: true)!;

    internal static string Show(Type type) => (Nullable.GetUnderlyingType(type) ?? type).FullName!;

    [Fact]
    public void Every_entity_view_has_Key_and_only_int_keyed_views_have_Id()
    {
        var assembly = Compile(Shop, "");
        foreach (var name in new[] { "Note", "Doc", "Code" })
        {
            var key = View(assembly, "Shop", name).GetProperty("Key");
            Assert.NotNull(key);
            Assert.Equal(RecordKeyName, Show(key!.PropertyType));
        }
        Assert.Equal("System.Int64", Show(View(assembly, "Shop", "Note").GetProperty("Id")!.PropertyType));
        Assert.Null(View(assembly, "Shop", "Doc").GetProperty("Id"));
        Assert.Null(View(assembly, "Shop", "Code").GetProperty("Id"));
    }

    [Fact]
    public void A_uuid_view_reads_its_key_from_the_record()
    {
        var assembly = Compile(Shop, "");
        var schema = new EntitySchema("Shop.Doc", [new("id", FieldKind.Id, Key: RecordKeyPartType.Uuid), new("title", FieldKind.String)]);
        var id = Guid.Parse("3f2504e0-4f89-41d3-9a0c-0305e82c3301");
        var record = EntityRecord.Create(schema, new Dictionary<string, object?> { ["id"] = RecordKey.Of(id), ["title"] = "t" });
        var view = View(assembly, "Shop", "Doc").GetMethod("Wrap")!.Invoke(null, [record])!;
        Assert.Equal(RecordKey.Of(id), view.GetType().GetProperty("Key")!.GetValue(view));
        Assert.Equal("t", view.GetType().GetProperty("Title")!.GetValue(view));
    }

    [Fact]
    public void Event_views_have_SourceKey_next_to_SourceId()
    {
        var assembly = Compile(Shop, "");
        var view = View(assembly, "Shop", "ChangedEvent");
        Assert.Equal(RecordKeyName, Show(view.GetProperty("SourceKey")!.PropertyType));
        Assert.Equal("System.Int64", Show(view.GetProperty("SourceId")!.PropertyType));
        var schema = new EntitySchema("Shop.Changed", [new("what", FieldKind.String)]);
        var source = RecordKey.Of(Guid.Parse("3f2504e0-4f89-41d3-9a0c-0305e82c3301"));
        var wrapped = view.GetMethod("Wrap")!.Invoke(null, [EventRecord.Create(schema, "Shop.Doc", source, new Dictionary<string, object?> { ["what"] = "w" })])!;
        Assert.Equal(source, view.GetProperty("SourceKey")!.GetValue(wrapped));
    }

    [Fact]
    public void Typed_Create_returns_RecordKey_for_uuid_and_string_entities_and_Int64_for_int_ones()
    {
        var assembly = Compile(Shop, "");
        var data = View(assembly, "Shop", "ShopData");
        string Returns(string method) => Show(data.GetMethod(method)!.ReturnType);
        Assert.Equal("System.Int64", Returns("CreateNote"));
        Assert.Equal(RecordKeyName, Returns("CreateDoc"));
        Assert.Equal(RecordKeyName, Returns("CreateCode"));
        string IdType(string method) => Show(data.GetMethod(method)!.GetParameters()[1].ParameterType);
        Assert.Equal("System.Int64", IdType("Touch"));
        Assert.Equal(RecordKeyName, IdType("TouchDoc"));
        Assert.Equal(RecordKeyName, IdType("TouchCode"));
    }

    [Fact]
    public void A_reference_write_type_is_RecordKey_only_for_a_non_int_target()
    {
        var assembly = Compile(Shop, "");
        string Type(string values, string property) => Show(View(assembly, "Shop", values).GetProperty(property)!.PropertyType);
        Assert.Equal("System.Int64", Type("NoteValues", "Parent"));
        Assert.Equal(RecordKeyName, Type("NoteValues", "Doc"));
        Assert.Equal(RecordKeyName, Type("NoteValues", "Code"));
        Assert.Equal("System.Int64", Type("DocValues", "Note"));
        Assert.Equal(RecordKeyName, Type("DocValues", "Sibling"));
        // The views keep reading a reference as a RecordRef whatever the target's key.
        Assert.Equal("Karu.Extensions.Sdk.RecordRef", Show(View(assembly, "Shop", "Note").GetProperty("Doc")!.PropertyType));
    }

    [Fact]
    public void A_query_parameter_of_type_ref_follows_the_target_key()
    {
        var assembly = Compile(Shop, "");
        var parameters = View(assembly, "Shop", "ShopData").GetMethod("NotesOf")!.GetParameters().ToDictionary(p => p.Name!, p => Show(p.ParameterType));
        Assert.Equal(RecordKeyName, parameters["doc"]);
        Assert.Equal("System.Int64", parameters["parent"]);
        Assert.Equal(RecordKeyName, parameters["code"]);
    }

    [Fact]
    public void An_assigned_key_is_a_required_Id_of_the_typed_create()
    {
        var assembly = Compile(Shop, "");
        var code = View(assembly, "Shop", "CodeValues").GetProperty("Id")!;
        Assert.Equal(RecordKeyName, Show(code.PropertyType));
        Assert.Contains(code.GetCustomAttributes(), a => a.GetType().Name == "RequiredMemberAttribute");
        Assert.Null(View(assembly, "Shop", "DocValues").GetProperty("Id"));
        Assert.Null(View(assembly, "Shop", "NoteValues").GetProperty("Id"));
    }

    [Fact]
    public void Typed_calls_pass_keys_to_the_string_api()
    {
        const string Probe = """
            using Karu.Extensions.Sdk;
            using Karu.Generated.Shop;
            public static class Probe
            {
                public static void Run(IHandlerData data)
                {
                    RecordKey doc = data.CreateDoc(new DocValues { Title = "d" });
                    RecordKey code = data.CreateCode(new CodeValues { Id = RecordKey.Of("A-1"), Label = "c" });
                    long note = data.CreateNote(new NoteValues { Title = "n", Doc = doc, Code = code, Parent = 3 });
                    data.Touch(note);
                    data.TouchDoc(doc);
                    data.TouchCode(code);
                    data.NotesOf(doc, parent: 4, code: code);
                }
            }
            """;
        Compile(Shop, Probe, out var compilation);
        var data = new Recorder();
        GeneratorTest.Invoke(compilation, "Probe", "Run", data);
        Assert.Equal(["Shop.Doc", "Shop.Code", "Shop.Note"], data.Creates.Select(c => c.Entity));
        Assert.Equal(RecordKey.Of("A-1"), data.Creates[1].Values["id"]);
        Assert.Equal(data.DocKey, data.Creates[2].Values["doc"]);
        Assert.Equal(RecordKey.Of("A-1"), data.Creates[2].Values["code"]);
        Assert.Equal(3L, data.Creates[2].Values["parent"]);
        Assert.Equal([("Shop.Touch", RecordKey.Of(7)), ("Shop.TouchDoc", data.DocKey), ("Shop.TouchCode", RecordKey.Of("A-1"))], data.Runs);
        var asked = data.Queries.Single();
        Assert.Equal(("Shop.NotesOf", data.DocKey, 4L, (object)RecordKey.Of("A-1")), (asked.Query, asked.Parameters!["doc"], asked.Parameters["parent"], asked.Parameters["code"]));
    }

    sealed class Recorder : IHandlerData
    {
        public RecordKey DocKey { get; } = RecordKey.Of(Guid.Parse("3f2504e0-4f89-41d3-9a0c-0305e82c3301"));
        public List<(string Entity, IReadOnlyDictionary<string, object?> Values)> Creates { get; } = [];
        public List<(string Command, RecordKey Key)> Runs { get; } = [];
        public List<(string Query, IReadOnlyDictionary<string, object?>? Parameters)> Queries { get; } = [];
        public HandlerQueryResult Query(string query, IReadOnlyDictionary<string, object?>? parameters = null, int page = 1, int size = 100)
        { Queries.Add((query, parameters)); return new([], 0); }
        public RecordKey Create(string entity, IReadOnlyDictionary<string, object?> values)
        {
            Creates.Add((entity, values));
            return entity == "Shop.Doc" ? DocKey : entity == "Shop.Code" ? (RecordKey)values["id"]! : RecordKey.Of(7);
        }
        public void Run(string command, RecordKey key, IReadOnlyDictionary<string, object?>? input = null) => Runs.Add((command, key));
    }

    // --- the Key collision rule (design D13) ---

    [Fact]
    public void An_entity_with_a_field_named_key_gets_no_generated_Key_and_no_diagnostic()
    {
        const string yaml = """
            entities:
              Safe:
                id: uuid
                fields:
                  key: { type: string }
              Plain:
                fields:
                  key: { type: int }
            """;
        var (driver, compilation) = GeneratorTest.Run(yaml, "", "/models/shop.app.yaml");
        GeneratorTest.Success(driver, compilation);
        Assert.DoesNotContain(driver.GetRunResult().Diagnostics, d => d.Id == "KARUG003");
        var assembly = Compile(yaml, "");
        // The property named Key is the field's own, not the record key; an int-keyed view keeps its Id.
        Assert.Equal("System.String", Show(View(assembly, "Shop", "Safe").GetProperty("Key")!.PropertyType));
        Assert.Equal("System.Int32", Show(View(assembly, "Shop", "Plain").GetProperty("Key")!.PropertyType));
        Assert.Equal("System.Int64", Show(View(assembly, "Shop", "Plain").GetProperty("Id")!.PropertyType));
        Assert.Single(View(assembly, "Shop", "Safe").GetProperties(), p => p.Name == "Key");
    }

    [Fact]
    public void An_entity_named_Key_compiles_without_a_generated_Key_member()
    {
        var assembly = Compile("entities:\n  Key:\n    id: uuid\n    fields:\n      label: { type: string }\n", "");
        Assert.Null(View(assembly, "Shop", "Key").GetProperty("Key"));
        Assert.NotNull(View(assembly, "Shop", "Key").GetProperty("Label"));
    }

    [Fact]
    public void An_event_with_a_field_named_sourceKey_gets_no_generated_SourceKey_and_no_diagnostic()
    {
        var assembly = Compile("events:\n  Odd:\n    fields:\n      sourceKey: string\n", "");
        var view = View(assembly, "Shop", "OddEvent");
        Assert.Equal("System.String", Show(view.GetProperty("SourceKey")!.PropertyType));
        Assert.Single(view.GetProperties(), p => p.Name == "SourceKey");
        Assert.Equal("System.Int64", Show(view.GetProperty("SourceId")!.PropertyType));
    }

    [Fact]
    public void A_reference_to_an_entity_of_another_feature_takes_that_entitys_key()
    {
        var orders = new ModelText("/models/orders.app.yaml", "entities: {Order: {fields: {shipper: {ref: Customers.Shipper}, plain: {ref: Customers.Plain}}}}\n"
            + "contracts: {Work: {kind: commandHandler, input: Order, data: {creates: [Order]}}}\ncommands: {Go: {on: Order, handler: Work}}");
        var customers = new ModelText("/models/customers.app.yaml", "entities: {Shipper: {id: uuid}, Plain: {}}");
        var driver = GeneratorTest.Driver(customers, orders).RunGeneratorsAndUpdateCompilation(GeneratorTest.Compilation(), out var compilation, out _);
        GeneratorTest.Success(driver, compilation);
        using var stream = new MemoryStream();
        Assert.True(compilation.Emit(stream).Success);
        var assembly = System.Runtime.Loader.AssemblyLoadContext.Default.LoadFromStream(new MemoryStream(stream.ToArray()));
        Assert.Equal(RecordKeyName, Show(View(assembly, "Orders", "OrderValues").GetProperty("Shipper")!.PropertyType));
        Assert.Equal("System.Int64", Show(View(assembly, "Orders", "OrderValues").GetProperty("Plain")!.PropertyType));
    }

    // --- a consumer project builds a uuid/string model (the ConsumerBuildTests pattern) ---

    [Collection("Consumer processes")]
    public sealed class Consumer(Xunit.Abstractions.ITestOutputHelper output)
    {
        [Fact]
        public async Task A_consumer_builds_and_runs_against_a_uuid_and_string_keyed_model()
        {
            using var harness = new ConsumerBuildHarness(output);
            var directory = harness.Consumer();
            File.WriteAllText(Path.Combine(directory, "catalogue.app.yaml"), Shop);
            File.WriteAllText(Path.Combine(directory, "Program.cs"), """
                using Karu.Extensions.Sdk;
                using Karu.Generated.Catalogue;

                var id = Guid.Parse("3f2504e0-4f89-41d3-9a0c-0305e82c3301");
                var doc = EntityRecord.Create(new EntitySchema("Catalogue.Doc", [new("id", FieldKind.Id, Key: RecordKeyPartType.Uuid), new("title", FieldKind.String)]),
                    new Dictionary<string, object?> { ["id"] = RecordKey.Of(id), ["title"] = "t" });
                var view = Doc.Wrap(doc);
                if (view.Key != RecordKey.Of(id) || view.Title != "t") return 1;
                var code = Code.Wrap(EntityRecord.Create(new EntitySchema("Catalogue.Code", [new("id", FieldKind.Id, Key: RecordKeyPartType.String), new("label", FieldKind.String)]),
                    new Dictionary<string, object?> { ["id"] = RecordKey.Of("A-1"), ["label"] = "l" }));
                if (code.Key?.AsString() != "A-1") return 2;
                var data = new Data();
                RecordKey created = data.CreateDoc(new DocValues { Title = "d" });
                data.TouchDoc(created);
                data.TouchCode(RecordKey.Of("A-1"));
                if (created != RecordKey.Of(id) || data.Ran != "Catalogue.TouchCode") return 3;
                Console.WriteLine("Uuid and string keys generated.");
                return 0;

                public sealed class Data : IHandlerData
                {
                    public string? Ran { get; private set; }
                    public HandlerQueryResult Query(string query, IReadOnlyDictionary<string, object?>? parameters = null, int page = 1, int size = 100) => new([], 0);
                    public RecordKey Create(string entity, IReadOnlyDictionary<string, object?> values) => RecordKey.Of(Guid.Parse("3f2504e0-4f89-41d3-9a0c-0305e82c3301"));
                    public void Run(string command, RecordKey key, IReadOnlyDictionary<string, object?>? input = null) => Ran = command;
                }
                """);
            var build = await harness.Build(directory);
            build.AssertSuccess();
            var run = await harness.Execute(directory);
            run.AssertSuccess();
            Assert.Contains("Uuid and string keys generated.", run.Output);
        }
    }
}
