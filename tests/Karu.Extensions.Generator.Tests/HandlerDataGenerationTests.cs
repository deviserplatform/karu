using System.Reflection;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using Microsoft.CodeAnalysis;

namespace Karu.Extensions.Generator.Tests;

/// <summary>Typed handler data (add-typed-handler-data, ADR-0038): the generated <c>&lt;Feature&gt;Data</c> methods and
/// write classes, compiled and invoked against a recording <see cref="IHandlerData"/>.</summary>
public sealed class HandlerDataGenerationTests
{
    /// <summary>Records every call and answers queries from canned rows, a page at a time, like the testing fake.</summary>
    public sealed class RecordingData : IHandlerData
    {
        public Dictionary<string, IReadOnlyList<EntityRecord>> Rows { get; } = [];
        public List<(string Query, IReadOnlyDictionary<string, object?>? Parameters, int Page, int Size)> Queries { get; } = [];
        public List<(string Entity, IReadOnlyDictionary<string, object?> Values)> Creates { get; } = [];
        public List<(string Command, long Id, IReadOnlyDictionary<string, object?>? Input)> Runs { get; } = [];
        public HandlerQueryResult Query(string query, IReadOnlyDictionary<string, object?>? parameters = null, int page = 1, int size = 100)
        {
            Queries.Add((query, parameters, page, size));
            var rows = Rows.TryGetValue(query, out var all) ? all : [];
            return new(rows.Skip((page - 1) * size).Take(size).ToArray(), rows.Count);
        }
        public RecordKey Create(string entity, IReadOnlyDictionary<string, object?> values) { Creates.Add((entity, values)); return 41 + Creates.Count; }
        public void Run(string command, RecordKey id, IReadOnlyDictionary<string, object?>? input = null) => Runs.Add((command, id, input));
    }

    const string Items = """
        entities:
          Item:
            fields:
              name: { type: string, required: true }
          Log:
            fields:
              item: { ref: Item, required: true }
              note: { type: string }
        queries:
          Items: { from: Item, select: [id] }
          Others: { from: Item, select: [id] }
        contracts:
          Work: { kind: commandHandler, input: Item, data: { queries: [Items], creates: [Log], commands: [Archive] } }
        commands:
          Process: { on: Item, handler: Work }
          Archive: { on: Item }
        """;

    static (GeneratorDriver Driver, Compilation Compilation) Items_(string source = "", string? yaml = null) =>
        GeneratorTest.Run(yaml ?? Items, source, "/models/items.app.yaml");

    static string[] Errors(Compilation compilation) =>
        compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.Id).ToArray();

    // --- Declared targets get methods ---

    [Fact]
    public void Declared_targets_get_methods_and_undeclared_ones_none()
    {
        var (driver, compilation) = Items_();
        GeneratorTest.Success(driver, compilation);
        var data = compilation.GetTypeByMetadataName("Karu.Generated.Items.ItemsData")!;
        Assert.True(data.IsStatic);
        Assert.Equal(["Archive", "CreateLog", "Items"], data.GetMembers().OfType<IMethodSymbol>().Where(m => m.DeclaredAccessibility == Accessibility.Public)
            .Select(m => m.Name).Order(StringComparer.Ordinal));
        Assert.All(data.GetMembers().OfType<IMethodSymbol>().Where(m => m.DeclaredAccessibility == Accessibility.Public), m => Assert.True(m.IsExtensionMethod));
        Assert.Empty(data.GetMembers("Others"));
    }

    [Fact]
    public void A_model_without_data_lists_gets_no_data_class()
    {
        var (driver, _) = Items_(yaml: Items.Replace(", data: { queries: [Items], creates: [Log], commands: [Archive] }", ""));
        Assert.DoesNotContain(GeneratorTest.Sources(driver).Keys, k => k.Contains("Data.g.cs") || k.Contains("Values.g.cs") || k.Contains("Args.g.cs"));
    }

    [Fact]
    public void A_target_named_by_several_contracts_gets_one_method()
    {
        var yaml = Items.Replace("  Process: { on: Item, handler: Work }", "  Process: { on: Item, handler: Work }\n  Again: { on: Item, handler: More }")
            .Replace("contracts:\n", "contracts:\n  More: { kind: commandHandler, input: Item, data: { queries: [Items.Items], commands: [Archive] } }\n");
        var (driver, compilation) = Items_(yaml: yaml);
        GeneratorTest.Success(driver, compilation);
        Assert.Single(compilation.GetTypeByMetadataName("Karu.Generated.Items.ItemsData")!.GetMembers("Items"));
    }

    [Fact]
    public void Removing_the_last_grant_breaks_the_build_at_the_call()
    {
        const string helper = """
            using Karu.Generated.Items;
            public static class Helper { public static void Run(Karu.Extensions.Sdk.IHandlerData data, long id) => data.Archive(id); }
            """;
        var (driver, compilation) = Items_(helper);
        GeneratorTest.Success(driver, compilation);
        (_, compilation) = Items_(helper, Items.Replace(", commands: [Archive]", ""));
        var error = Assert.Single(compilation.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
        Assert.Equal("CS1061", error.Id);
        Assert.Equal("Implementation.cs", error.Location.SourceTree!.FilePath);
    }

    [Fact]
    public void Each_call_uses_the_string_API_with_the_qualified_name()
    {
        var (driver, compilation) = Items_("""
            using Karu.Generated.Items;
            public static class Probe
            {
                public static long Run(Karu.Extensions.Sdk.IHandlerData data)
                {
                    data.Items();
                    data.Archive(7);
                    return data.CreateLog(new() { Item = 7, Note = "done" });
                }
            }
            """);
        GeneratorTest.Success(driver, compilation);
        var data = new RecordingData();
        Assert.Equal(42L, GeneratorTest.Invoke(compilation, "Probe", "Run", data));
        Assert.Equal(("Items.Items", 1, 100), (data.Queries[0].Query, data.Queries[0].Page, data.Queries[0].Size));
        Assert.Empty(data.Queries[0].Parameters!);
        Assert.Equal(("Items.Archive", 7L), (data.Runs[0].Command, data.Runs[0].Id));
        Assert.Null(data.Runs[0].Input);
        Assert.Equal("Items.Log", data.Creates[0].Entity);
        Assert.Equal(new Dictionary<string, object?> { ["item"] = 7L, ["note"] = "done" }, data.Creates[0].Values);
    }

    // --- Queries ---

    const string Catalogue = """
        entities:
          Product:
            fields:
              sku: { type: string, required: true }
          Stock:
            fields:
              product: { ref: Product, required: true }
              onHand: { type: int, required: true }
              reserved: { type: int, required: true }
              counted: { type: date }
              label: { type: string }
              price: { type: decimal }
              active: { type: bool }
              at: { type: datetime }
        queries:
          StockByProduct:
            from: Stock
            select: [id]
            params:
              productId: { ref: Product, required: true }
            where:
              product: { param: productId }
          Search:
            from: Stock
            select: [id, onHand]
            params:
              after: { type: date }
              text: { type: string }
              minimum: { type: int, required: true }
              price: { type: decimal }
              active: { type: bool }
              at: { type: datetime }
            where:
              all:
                - counted: { param: after }
                - label: { param: text }
                - onHand: { param: minimum }
                - price: { param: price }
                - active: { param: active }
                - at: { param: at }
        contracts:
          Reserve: { kind: commandHandler, input: Stock, data: { queries: [StockByProduct, Search], commands: [ReserveStock] } }
        commands:
          ReserveStock:
            on: Stock
            handler: Reserve
            input:
              quantity: { type: int, required: true }
              reason: { type: enum, values: [Order, Manual], required: true, default: Order }
              note: { type: string }
        """;

    static EntitySchema StockSchema()
    {
        FieldDef Field(string name, FieldType type, bool required = true) => new(name, type, type == FieldType.Ref ? Naming.ReferenceColumn(name) : Naming.Column(name),
            Label.ForField("catalogue", "Stock", name), required: required, target: type == FieldType.Ref ? new ReferenceTarget("Catalogue.Product", "catalogue_product") : null);
        return SchemaMap.Entity(new EntityDef("catalogue", "Stock", [Field("product", FieldType.Ref), Field("onHand", FieldType.Int), Field("reserved", FieldType.Int)]));
    }

    static EntityRecord Stock(EntitySchema schema, long id, int onHand) =>
        EntityRecord.Create(schema, new Dictionary<string, object?> { ["id"] = id, ["product"] = new RecordRef(3, "P-3"), ["onHand"] = onHand, ["reserved"] = 0 });

    [Fact]
    public void A_query_returns_typed_rows_and_takes_a_record_id_for_a_ref_parameter()
    {
        var (driver, compilation) = GeneratorTest.Run(Catalogue, """
            using Karu.Generated.Catalogue;
            public static class Probe
            {
                public static int OnHand(Karu.Extensions.Sdk.IHandlerData data)
                {
                    var stock = System.Linq.Enumerable.Single(data.StockByProduct(3));
                    return stock.OnHand;
                }
            }
            """);
        GeneratorTest.Success(driver, compilation);
        var data = new RecordingData { Rows = { ["Catalogue.StockByProduct"] = [Stock(StockSchema(), 9, 5)] } };
        Assert.Equal(5, GeneratorTest.Invoke(compilation, "Probe", "OnHand", data));
        Assert.Equal(new Dictionary<string, object?> { ["productId"] = 3L }, data.Queries.Single().Parameters);
        var method = Assert.Single(compilation.GetTypeByMetadataName("Karu.Generated.Catalogue.CatalogueData")!.GetMembers("StockByProduct").OfType<IMethodSymbol>());
        Assert.Equal("IReadOnlyList<Stock>", method.ReturnType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat));
    }

    [Fact]
    public void Passing_a_string_for_a_ref_parameter_fails_compilation()
    {
        var (_, compilation) = GeneratorTest.Run(Catalogue, """
            using Karu.Generated.Catalogue;
            public static class Probe { public static object Rows(Karu.Extensions.Sdk.IHandlerData data) => data.StockByProduct("3"); }
            """);
        Assert.Equal(["CS1503"], Errors(compilation));
    }

    [Fact]
    public void A_query_reads_every_page_in_order()
    {
        var (driver, compilation) = GeneratorTest.Run(Catalogue, """
            using System.Linq;
            using Karu.Generated.Catalogue;
            public static class Probe { public static long[] Ids(Karu.Extensions.Sdk.IHandlerData data) => data.StockByProduct(3).Select(s => s.Id!.Value).ToArray(); }
            """);
        GeneratorTest.Success(driver, compilation);
        var schema = StockSchema();
        var data = new RecordingData { Rows = { ["Catalogue.StockByProduct"] = Enumerable.Range(1, 230).Select(i => Stock(schema, i, 1)).ToArray() } };
        Assert.Equal(Enumerable.Range(1, 230).Select(i => (long)i), (long[])GeneratorTest.Invoke(compilation, "Probe", "Ids", data)!);
        Assert.Equal([1, 2, 3], data.Queries.Select(q => q.Page));
        Assert.All(data.Queries, q => Assert.Equal(100, q.Size));
    }

    [Fact]
    public void Query_parameters_are_typed_required_first_and_null_optional_ones_are_left_out()
    {
        var (driver, compilation) = GeneratorTest.Run(Catalogue, """
            using Karu.Generated.Catalogue;
            public static class Probe
            {
                public static void All(Karu.Extensions.Sdk.IHandlerData data) => data.Search(2, new System.DateOnly(2026, 1, 2), "tv", 9.5m, true, new System.DateTime(2026, 1, 2, 3, 4, 5, System.DateTimeKind.Utc));
                public static void Some(Karu.Extensions.Sdk.IHandlerData data) => data.Search(minimum: 2, text: "tv");
            }
            """);
        GeneratorTest.Success(driver, compilation);
        var method = Assert.Single(compilation.GetTypeByMetadataName("Karu.Generated.Catalogue.CatalogueData")!.GetMembers("Search").OfType<IMethodSymbol>());
        Assert.Equal(["data", "minimum", "after", "text", "price", "active", "at"], method.Parameters.Select(p => p.Name));
        Assert.Equal(["IHandlerData", "int", "DateOnly?", "string?", "decimal?", "bool?", "DateTime?"],
            method.Parameters.Select(p => p.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat.WithMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.UseSpecialTypes | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier))));
        Assert.All(method.Parameters.Skip(2), p => Assert.True(p.HasExplicitDefaultValue && p.ExplicitDefaultValue is null));
        var data = new RecordingData();
        GeneratorTest.Invoke(compilation, "Probe", "All", data);
        GeneratorTest.Invoke(compilation, "Probe", "Some", data);
        Assert.Equal(["after", "text", "minimum", "price", "active", "at"], data.Queries[0].Parameters!.Keys);
        Assert.Equal(new Dictionary<string, object?> { ["text"] = "tv", ["minimum"] = 2 }, data.Queries[1].Parameters);
    }

    [Fact]
    public void Query_parameter_types_match_the_runtime_loader()
    {
        using var folder = new TempModel("catalogue", Catalogue);
        var built = Karu.Model.MetamodelBuilder.Build(folder.Path);
        Assert.True(built.Model is not null, string.Join("\n", built.Diagnostics.Select(d => d.ToString())));
        var query = built.Model!.Queries.Single(q => q.QualifiedName == "Catalogue.Search");
        var (driver, compilation) = GeneratorTest.Run(Catalogue);
        GeneratorTest.Success(driver, compilation);
        GeneratorTest.InAssembly(compilation, assembly =>
        {
            var method = assembly.GetType("Karu.Generated.Catalogue.CatalogueData")!.GetMethod("Search")!;
            foreach (var parameter in query.Params)
            {
                var generated = method.GetParameters().Single(p => p.Name == parameter.Name);
                var expected = parameter.Field.Type switch
                {
                    FieldType.String => typeof(string), FieldType.Int => typeof(int), FieldType.Decimal => typeof(decimal), FieldType.Bool => typeof(bool),
                    FieldType.Date => typeof(DateOnly), FieldType.DateTime => typeof(DateTime), FieldType.Ref => typeof(long), _ => null
                };
                Assert.Equal(expected, Nullable.GetUnderlyingType(generated.ParameterType) ?? generated.ParameterType);
                Assert.Equal(!parameter.Required, generated.IsOptional);
            }
            return true;
        });
        var byProduct = built.Model.Queries.Single(q => q.QualifiedName == "Catalogue.StockByProduct").Params.Single();
        Assert.Equal(FieldType.Ref, byProduct.Field.Type);
    }

    [Fact]
    public void Renaming_a_parameter_breaks_a_named_argument()
    {
        const string call = """
            using Karu.Generated.Catalogue;
            public static class Probe { public static object Rows(Karu.Extensions.Sdk.IHandlerData data) => data.StockByProduct(productId: 3); }
            """;
        var (driver, compilation) = GeneratorTest.Run(Catalogue, call);
        GeneratorTest.Success(driver, compilation);
        (_, compilation) = GeneratorTest.Run(Catalogue.Replace("productId", "product"), call);
        Assert.Contains("CS1739", Errors(compilation));
    }

    [Theory]
    [InlineData("Lookup: { from: Stock, select: [onHand] }")]
    [InlineData("Lookup: { from: Stock, select: [id], sql: lookup.sql }")]
    [InlineData("Lookup: { from: Missing, select: [id] }")]
    [InlineData("Lookup: { from: Stock, select: [id], params: { kind: { type: enum, values: [A] } } }")]
    public void A_query_handler_data_cannot_run_gets_no_method(string query)
    {
        var yaml = Catalogue.Replace("queries:\n", "queries:\n  " + query + "\n").Replace("[StockByProduct, Search]", "[StockByProduct, Search, Lookup]");
        var (driver, compilation) = GeneratorTest.Run(yaml);
        GeneratorTest.Success(driver, compilation);
        Assert.Empty(compilation.GetTypeByMetadataName("Karu.Generated.Catalogue.CatalogueData")!.GetMembers("Lookup"));
    }

    // --- Commands ---

    [Fact]
    public void A_command_runs_with_typed_args()
    {
        var (driver, compilation) = GeneratorTest.Run(Catalogue, """
            using Karu.Generated.Catalogue;
            public static class Probe
            {
                public static void Reserve(Karu.Extensions.Sdk.IHandlerData data) => data.ReserveStock(7, new() { Quantity = 2 });
                public static void Manual(Karu.Extensions.Sdk.IHandlerData data) => data.ReserveStock(7, new() { Quantity = 1, Reason = ReserveStockInputReason.Manual, Note = "count" });
            }
            """);
        GeneratorTest.Success(driver, compilation);
        var data = new RecordingData();
        GeneratorTest.Invoke(compilation, "Probe", "Reserve", data);
        GeneratorTest.Invoke(compilation, "Probe", "Manual", data);
        Assert.Equal(("Catalogue.ReserveStock", 7L), (data.Runs[0].Command, data.Runs[0].Id));
        Assert.Equal(new Dictionary<string, object?> { ["quantity"] = 2 }, data.Runs[0].Input);
        Assert.Equal(new Dictionary<string, object?> { ["quantity"] = 1, ["reason"] = "Manual", ["note"] = "count" }, data.Runs[1].Input);
        var args = compilation.GetTypeByMetadataName("Karu.Generated.Catalogue.ReserveStockArgs")!;
        Assert.True(args.IsSealed);
        Assert.Equal(["Quantity"], args.GetMembers().OfType<IPropertySymbol>().Where(p => p.IsRequired).Select(p => p.Name));
    }

    [Fact]
    public void A_command_with_a_required_input_needs_its_args_and_one_without_input_takes_none()
    {
        var yaml = Catalogue.Replace("commands: [ReserveStock]", "commands: [ReserveStock, Recount]") + "\n  Recount: { on: Stock }\n";
        var (driver, compilation) = GeneratorTest.Run(yaml);
        GeneratorTest.Success(driver, compilation);
        var data = compilation.GetTypeByMetadataName("Karu.Generated.Catalogue.CatalogueData")!;
        Assert.Equal(["data", "id"], Assert.Single(data.GetMembers("Recount").OfType<IMethodSymbol>()).Parameters.Select(p => p.Name));
        Assert.False(Assert.Single(data.GetMembers("ReserveStock").OfType<IMethodSymbol>()).Parameters[2].IsOptional);
        Assert.Null(compilation.GetTypeByMetadataName("Karu.Generated.Catalogue.RecountArgs"));
        (_, compilation) = GeneratorTest.Run(yaml, """
            using Karu.Generated.Catalogue;
            public static class Probe { public static void Reserve(Karu.Extensions.Sdk.IHandlerData data) => data.ReserveStock(7, new() { Note = "x" }); }
            """);
        Assert.Equal(["CS9035"], Errors(compilation));
    }

    [Theory]
    [InlineData("  Recount: { on: Stock, kind: update }")]
    [InlineData("  Recount: { on: Stock, collection: { name: lines, action: remove } }")]
    public void A_standard_or_collection_command_gets_no_method(string command)
    {
        var yaml = Catalogue.Replace("commands: [ReserveStock]", "commands: [ReserveStock, Recount]") + "\n" + command + "\n";
        var (driver, compilation) = GeneratorTest.Run(yaml);
        Assert.Empty(compilation.GetTypeByMetadataName("Karu.Generated.Catalogue.CatalogueData")!.GetMembers("Recount"));
        Assert.DoesNotContain(driver.GetRunResult().Diagnostics, d => d.Id == "CS8785");
    }

    // --- Creates ---

    const string Sales = """
        valueObjects:
          Address:
            fields:
              city: { type: string, required: true }
              country: { type: string }
        types:
          Quantity: { type: int, min: 1 }
          Stage: { type: enum, values: [New, Old], default: New }
        entities:
          Product:
            fields:
              sku: { type: string, required: true }
          Order:
            aggregate: true
            fields:
              owner: { type: string, required: true }
              number: { type: string, required: true }
              shipping: { value: Address, required: true }
              billing: { value: Address }
              status: { type: enum, required: true, values: [Open, Paid], default: Open }
              stage: Stage
              placedAt: datetime
              due: date?
              replaces: Order?
              total: { type: decimal, computed: OrderTotal }
            children:
              lines: { entity: OrderLine, key: product }
              notes: OrderNote
            ownership: { field: owner }
          OrderLine:
            fields:
              product: { ref: Product, required: true }
              sku: { snapshot: product.sku }
              quantity: Quantity
          OrderNote:
            fields:
              text: { type: string, required: true }
          Reservation:
            fields:
              order: Order
              stock: Product
              quantity: Quantity
              status: { type: enum, required: true, values: [Held, Released], default: Held }
        contracts:
          OrderTotal: { kind: calculation, input: Order, output: decimal }
          Place: { kind: commandHandler, input: Order, data: { creates: [Order, Reservation] } }
        commands:
          PlaceOrder: { on: Order, handler: Place }
        """;

    [Fact]
    public void A_root_is_created_with_children_and_a_value_field()
    {
        var (driver, compilation) = GeneratorTest.Run(Sales, """
            using Karu.Generated.Sales;
            public static class Probe
            {
                public static long Create(Karu.Extensions.Sdk.IHandlerData data) => data.CreateOrder(new()
                {
                    Number = "O-1",
                    Shipping = new AddressValue("Bern", "CH"),
                    Status = OrderStatus.Paid,
                    PlacedAt = new System.DateTime(2026, 11, 27, 0, 0, 0, System.DateTimeKind.Utc),
                    Replaces = 5,
                    Lines = [new() { Product = 3, Quantity = 2 }, new() { Product = 4, Quantity = 1, Sku = "B" }],
                });
            }
            """, "/models/sales.app.yaml");
        GeneratorTest.Success(driver, compilation);
        var data = new RecordingData();
        Assert.Equal(42L, GeneratorTest.Invoke(compilation, "Probe", "Create", data));
        var (entity, values) = data.Creates.Single();
        Assert.Equal("Sales.Order", entity);
        Assert.Equal(["number", "shipping", "status", "placedAt", "replaces", "lines"], values.Keys);
        Assert.Equal(new Dictionary<string, object?> { ["city"] = "Bern", ["country"] = "CH" }, (IReadOnlyDictionary<string, object?>)values["shipping"]!);
        Assert.Equal("Paid", values["status"]);
        Assert.Equal(5L, values["replaces"]);
        var lines = Assert.IsType<List<IReadOnlyDictionary<string, object?>>>(values["lines"]);
        Assert.Equal(new Dictionary<string, object?> { ["product"] = 3L, ["quantity"] = 2 }, lines[0]);
        Assert.Equal(new Dictionary<string, object?> { ["product"] = 4L, ["sku"] = "B", ["quantity"] = 1 }, lines[1]);
    }

    [Fact]
    public void Required_members_follow_the_model_and_platform_fields_are_optional()
    {
        var (driver, compilation) = GeneratorTest.Run(Sales, path: "/models/sales.app.yaml");
        GeneratorTest.Success(driver, compilation);
        string[] Required(string type) => compilation.GetTypeByMetadataName("Karu.Generated.Sales." + type)!.GetMembers().OfType<IPropertySymbol>()
            .Where(p => p.IsRequired).Select(p => p.Name).ToArray();
        IPropertySymbol Property(string type, string name) => compilation.GetTypeByMetadataName("Karu.Generated.Sales." + type)!.GetMembers(name).OfType<IPropertySymbol>().Single();
        Assert.Equal(["Number", "Shipping", "PlacedAt"], Required("OrderValues"));
        Assert.Equal(["Product", "Quantity"], Required("OrderLineValues"));
        Assert.Equal(["Order", "Stock", "Quantity"], Required("ReservationValues"));
        Assert.Equal(NullableAnnotation.Annotated, Property("OrderValues", "Owner").Type.NullableAnnotation);
        Assert.Equal(NullableAnnotation.Annotated, Property("OrderLineValues", "Sku").Type.NullableAnnotation);
        Assert.Equal("long", Property("OrderValues", "Replaces").Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat).TrimEnd('?'));
        Assert.Equal("OrderStatus?", Property("OrderValues", "Status").Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat));
        Assert.Equal("OrderStage?", Property("OrderValues", "Stage").Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat));
        Assert.Empty(compilation.GetTypeByMetadataName("Karu.Generated.Sales.OrderValues")!.GetMembers("Total"));
        Assert.Equal("IReadOnlyList<OrderNoteValues>?", Property("OrderValues", "Notes").Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat));
    }

    [Fact]
    public void A_missing_required_value_fails_compilation()
    {
        var (_, compilation) = GeneratorTest.Run(Sales, """
            using Karu.Generated.Sales;
            public static class Probe { public static long Create(Karu.Extensions.Sdk.IHandlerData data) => data.CreateReservation(new() { Order = 1, Stock = 7 }); }
            """, "/models/sales.app.yaml");
        var error = Assert.Single(compilation.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
        Assert.Equal("CS9035", error.Id);
        Assert.Contains("Quantity", error.GetMessage());
    }

    [Fact]
    public void A_child_entity_gets_no_create_method()
    {
        var (driver, compilation) = GeneratorTest.Run(Sales.Replace("creates: [Order, Reservation]", "creates: [Order, Reservation, OrderLine]"), path: "/models/sales.app.yaml");
        GeneratorTest.Success(driver, compilation);
        Assert.Empty(compilation.GetTypeByMetadataName("Karu.Generated.Sales.SalesData")!.GetMembers("CreateOrderLine"));
    }

    [Fact]
    public void Cross_feature_targets_live_in_their_own_feature()
    {
        var catalogue = new ModelText("/models/catalogue.app.yaml", Catalogue);
        var sales = new ModelText("/models/sales.app.yaml", """
            entities:
              Cart:
                fields:
                  note: { type: string }
            contracts:
              Checkout: { kind: commandHandler, input: Cart, data: { queries: [Catalogue.StockByProduct], commands: [Catalogue.ReserveStock] } }
            commands:
              PlaceOrder: { on: Cart, handler: Checkout }
            """);
        var driver = GeneratorTest.Driver(catalogue, sales).RunGeneratorsAndUpdateCompilation(GeneratorTest.Compilation("""
            using Karu.Generated.Catalogue;
            public static class Probe { public static void Run(Karu.Extensions.Sdk.IHandlerData data) { foreach (var s in data.StockByProduct(3)) data.ReserveStock(s.Id!.Value, new() { Quantity = 1 }); } }
            """), out var compilation, out _);
        GeneratorTest.Success(driver, compilation);
        Assert.DoesNotContain(GeneratorTest.Sources(driver).Keys, k => k.StartsWith("Sales.SalesData", StringComparison.Ordinal));
    }

    // --- Collisions ---

    [Fact]
    public void A_create_name_colliding_with_a_command_is_KARUG003_at_the_second_entry()
    {
        const string yaml = """
            entities:
              Item: {}
              Log: {}
            contracts:
              Work: { kind: commandHandler, input: Item, data: { commands: [CreateLog] } }
              More: { kind: commandHandler, input: Item, data: { creates: [Log] } }
            commands:
              CreateLog: { on: Item }
              Process: { on: Item, handler: Work }
              Again: { on: Item, handler: More }
            """;
        var (driver, compilation) = GeneratorTest.Run(yaml, path: "/models/items.app.yaml");
        var error = Assert.Single(driver.GetRunResult().Diagnostics);
        Assert.Equal("KARUG003", error.Id);
        Assert.Contains("ItemsData.CreateLog", error.GetMessage());
        Assert.Equal(5, error.Location.GetLineSpan().StartLinePosition.Line);
        Assert.Single(compilation.GetTypeByMetadataName("Karu.Generated.Items.ItemsData")!.GetMembers("CreateLog"));
    }

    [Theory]
    [InlineData("entities: { Item: {}, ItemsData: {} }\ncontracts: { Work: { kind: commandHandler, input: Item, data: { creates: [Item] } } }")]
    [InlineData("entities: { Item: {}, ItemValues: {} }\ncontracts: { Work: { kind: commandHandler, input: Item, data: { creates: [Item] } } }")]
    [InlineData("entities: { Item: {}, ArchiveArgs: {} }\ncontracts: { Work: { kind: commandHandler, input: Item, data: { commands: [Archive] } } }\ncommands: { Archive: { on: Item, input: { note: string } } }")]
    [InlineData("entities: { Item: { fields: { toValues: string } } }\ncontracts: { Work: { kind: commandHandler, input: Item, data: { creates: [Item] } } }")]
    [InlineData("entities: { Item: { fields: { itemValues: string } } }\ncontracts: { Work: { kind: commandHandler, input: Item, data: { creates: [Item] } } }")]
    [InlineData("entities: { Item: {} }\nqueries: { Find: { from: Item, select: [id], params: { data: { type: int } } } }\ncontracts: { Work: { kind: commandHandler, input: Item, data: { queries: [Find] } } }")]
    [InlineData("entities: { Item: {} }\nqueries: { Rows: { from: Item, select: [id] } }\ncontracts: { Work: { kind: commandHandler, input: Item, data: { queries: [Rows] } } }")]
    [InlineData("entities: { Item: {} }\nqueries: { Archive: { from: Item, select: [id] } }\ncontracts: { Work: { kind: commandHandler, input: Item, data: { queries: [Archive], commands: [Archive] } } }\ncommands: { Archive: { on: Item } }")]
    public void Generated_handler_data_name_collisions_are_KARUG003(string yaml)
    {
        var (driver, _) = GeneratorTest.Run(yaml, path: "/models/items.app.yaml");
        Assert.Contains(driver.GetRunResult().Diagnostics, d => d.Id == "KARUG003");
        Assert.DoesNotContain(driver.GetRunResult().Diagnostics, d => d.Id == "CS8785");
    }

    /// <summary>A model folder in a temp directory: <c>app.yaml</c>, the default SQLite data source and one feature.</summary>
    sealed class TempModel : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "karu-handler-data-" + Guid.NewGuid().ToString("N"));
        public TempModel(string feature, string yaml)
        {
            Directory.CreateDirectory(System.IO.Path.Combine(Path, "features", feature));
            Directory.CreateDirectory(System.IO.Path.Combine(Path, "infra"));
            File.WriteAllText(System.IO.Path.Combine(Path, "app.yaml"), $"schemaVersion: 1\nname: probe\nfeatures: [{feature}]\n");
            File.WriteAllText(System.IO.Path.Combine(Path, "infra", "datasources.yaml"), "default: { dialect: sqlite, file: data/app.db }\n");
            File.WriteAllText(System.IO.Path.Combine(Path, "features", feature, feature + ".app.yaml"), yaml);
        }
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
