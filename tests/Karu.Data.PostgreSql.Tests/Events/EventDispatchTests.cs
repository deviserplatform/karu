using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Dapper;
using Karu.Data.Commands;
using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Data.Records;
using Karu.Data.Schema;
using Karu.Data.PostgreSql.Tests.Records;
using Karu.Extensions;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using MetaKind = Karu.Metamodel.ContractKind;

namespace Karu.Data.PostgreSql.Tests.Events;

/// <summary>
/// add-handlers-and-events group 8 on PostgreSQL: the port of the SQLite EventDispatchTests, with the same code-built
/// model, data and expectations (EventShop, EventImpls and EventScenarios are copied from there; keep the copies in
/// step). Each test runs in a fresh schema. Rollback_on_a_unique_violation is event-subscribers "Rollback on
/// PostgreSQL": a unique violation in a subscriber's write aborts the transaction, the response text equals SQLite's
/// (<see cref="EventScenarios.UniqueResponse"/>), and no row of the command or of any subscriber write is stored.
/// </summary>
public class EventDispatchTests : IDisposable
{
    private readonly PgSchema _schema = new();

    /// <summary>xUnit does not construct the class for a skipped [PostgresFact], so the schema needs no guard.</summary>
    public EventDispatchTests() => EventShop.CreateTables(_schema.Provider, _schema.Open);

    public void Dispose() => _schema.Dispose();

    private EventShop.Db D => new(_schema.Provider, _schema.Open);

    // 8.1 Payload and firing.
    [PostgresFact] public void Payload_of_ProductRepriced() => EventScenarios.Payload_of_ProductRepriced(D);
    [PostgresFact] public void Delete_fills_from_the_record_before_the_delete() => EventScenarios.Delete_fills_from_the_record_before_the_delete(D);
    [PostgresFact] public void Plain_update_fires_nothing() => EventScenarios.Plain_update_fires_nothing(D);
    [PostgresFact] public void Refused_command_fires_nothing() => EventScenarios.Refused_command_fires_nothing(D);
    [PostgresFact] public void Events_fire_once_each_in_emits_order() => EventScenarios.Events_fire_once_each_in_emits_order(D);
    [PostgresFact] public void Emits_without_subscribers_needs_no_invoker() => EventScenarios.Emits_without_subscribers_needs_no_invoker(D);

    // 8.2 Dispatch and writes.
    [PostgresFact] public void Price_change_recorded_with_the_reprice() => EventScenarios.Price_change_recorded_with_the_reprice(D);
    [PostgresFact] public void Write_through_the_pipeline() => EventScenarios.Write_through_the_pipeline(D);
    [PostgresFact] public void Command_run_by_a_subscriber() => EventScenarios.Command_run_by_a_subscriber(D);
    [PostgresFact] public void Subscribers_run_in_model_order_across_two_features() => EventScenarios.Subscribers_run_in_model_order_across_two_features(D);

    // 8.3 Rollback and nesting.
    [PostgresFact] public void Subscriber_throws() => EventScenarios.Subscriber_throws(D);
    [PostgresFact] public void Subscriber_refuses() => EventScenarios.Subscriber_refuses(D);
    [PostgresFact] public void Two_levels() => EventScenarios.Two_levels(D);
    [PostgresFact] public void Events_nested_too_deep() => EventScenarios.Events_nested_too_deep(D);
    [PostgresFact] public void Rollback_on_a_unique_violation() => EventScenarios.Rollback_on_a_unique_violation(D);
}

/// <summary>Command handlers and subscriber helpers of the event tests, bound with <see cref="InProcessInvoker"/>.</summary>
internal static class EventImpls
{
    /// <summary>The sample's handler: price up or down by percent, rounded half away from zero to 2 places.</summary>
    public sealed class ApplyPriceChange : CommandHandler
    {
        public override HandlerResult Handle(EntityRecord record, EntityRecord input)
        {
            var price = record.Get<decimal>("price");
            var percent = input.Get<decimal>("percent");
            return HandlerResult.Ok.Set("price", Math.Round(price * (100 + percent) / 100, 2, MidpointRounding.AwayFromZero));
        }
    }

    public sealed class NoChange : CommandHandler
    {
        public override HandlerResult Handle(EntityRecord record, EntityRecord input) => HandlerResult.Ok;
    }

    /// <summary>Price plus 1, so every Ping and Pong run writes.</summary>
    public sealed class AddOne : CommandHandler
    {
        public override HandlerResult Handle(EntityRecord record, EntityRecord input) =>
            HandlerResult.Ok.Set("price", (record.Get<decimal?>("price") ?? 0m) + 1m);
    }

    /// <summary>A subscriber whose behaviour the test gives; it appends its name to <paramref name="log"/> and keeps every
    /// event it got.</summary>
    public sealed class Fn(string name, List<string> log, Func<EventRecord, SubscriberResult> handle) : EventSubscriber
    {
        public List<EventRecord> Seen { get; } = [];

        public override SubscriberResult Handle(EventRecord e)
        {
            log.Add(name);
            Seen.Add(e);
            return handle(e);
        }
    }
}

/// <summary>
/// The event fixture. Feature catalogue: Product (sku unique, name, price, percent, status with a lifecycle), PriceChange,
/// Tag (code unique), Audit (with the explicit CreateAudit, which emits AuditCreated) and Note; commands RepriceProduct
/// (handler, Active only, emits ProductRepriced), NoteProduct (emits ProductNoted then ProductRepriced),
/// DiscontinueProduct, ArchiveProduct (transition, emits ProductArchived), PingProduct and PongProduct (emit Ping and
/// Pong), DeleteProduct (kind delete, emits ProductDeleted). Feature inventory: StockNote. Each test builds the model
/// with its own subscribers (<see cref="Build"/>).
/// </summary>
internal static class EventShop
{
    internal sealed record Db(IDialectProvider Provider, Func<DbConnection> Open);

    /// <summary>A subscriber of a test model: its feature, contract name, qualified event and implementation.</summary>
    internal sealed record Sub(string Feature, string Handler, string Event, IEventSubscriber Impl);

    private static FieldDef F(string feature, string entity, string name, FieldType type, bool required = false, bool unique = false,
        IReadOnlyList<string>? values = null, bool readOnly = false, string? defaultValue = null, decimal? min = null) =>
        new(name, type, Naming.Column(name), Label.ForField(feature, entity, name), required: required, unique: unique,
            min: min, enumValues: values, readOnly: readOnly, defaultValue: defaultValue, precision: 12, scale: 2);

    public static EntityDef Product { get; } = new("catalogue", "Product",
    [
        F("catalogue", "Product", "sku", FieldType.String, required: true, unique: true),
        F("catalogue", "Product", "name", FieldType.String, required: true),
        F("catalogue", "Product", "price", FieldType.Decimal, min: 0),
        F("catalogue", "Product", "percent", FieldType.Decimal),
        F("catalogue", "Product", "status", FieldType.Enum, required: true, values: ["Draft", "Active", "Discontinued"], readOnly: true, defaultValue: "Draft"),
    ])
    {
        StateMachines = [new StateMachineDef("status", [new StateMoves("Draft", ["Active"]), new StateMoves("Active", ["Discontinued"])])],
    };

    public static EntityDef PriceChange { get; } = new("catalogue", "PriceChange",
    [
        new("product", FieldType.Ref, Naming.ReferenceColumn("product"), Label.ForField("catalogue", "PriceChange", "product"), required: true,
            target: new ReferenceTarget("Catalogue.Product", Naming.Table("catalogue", "Product"))),
        F("catalogue", "PriceChange", "price", FieldType.Decimal, required: true, min: 0),
        F("catalogue", "PriceChange", "percent", FieldType.Decimal, required: true),
    ]);

    public static EntityDef Tag { get; } = new("catalogue", "Tag", [F("catalogue", "Tag", "code", FieldType.String, required: true, unique: true)]);

    public static EntityDef Audit { get; } = new("catalogue", "Audit", [F("catalogue", "Audit", "text", FieldType.String, required: true)]);

    public static EntityDef Note { get; } = new("catalogue", "Note", [F("catalogue", "Note", "text", FieldType.String, required: true)]);

    public static EntityDef StockNote { get; } = new("inventory", "StockNote", [F("inventory", "StockNote", "text", FieldType.String, required: true)]);

    public static IReadOnlyList<EntityDef> Entities { get; } = [Product, PriceChange, Tag, Audit, Note, StockNote];

    private static FieldDef Percent(string command) =>
        new("percent", FieldType.Decimal, Naming.Column("percent"), Label.ForField("catalogue", command, "percent"),
            required: true, min: -50, max: 100, precision: 5, scale: 2);

    private static readonly ConditionDef Active = new CondCompare("status", CondOp.Eq, "Active");

    private static CommandDef Custom(string name, string? handler, IReadOnlyList<string> emits, IReadOnlyList<FieldDef>? input = null,
        ConditionDef? availableWhen = null, TransitionDef? transition = null) =>
        new(name, "catalogue", "Catalogue.Product", CommandKind.Custom, transition, availableWhen, input ?? [], [], [],
            handler: handler is null ? null : "Catalogue." + handler, emits: emits.Select(e => "Catalogue." + e).ToList());

    public static readonly CommandDef RepriceProduct = Custom("RepriceProduct", "ApplyPriceChange", ["ProductRepriced"], [Percent("RepriceProduct")], Active);
    public static readonly CommandDef NoteProduct = Custom("NoteProduct", "NoChange", ["ProductNoted", "ProductRepriced"], [Percent("NoteProduct")]);
    public static readonly CommandDef DiscontinueProduct = Custom("DiscontinueProduct", null, [], transition: new TransitionDef("status", ["Active"], "Discontinued"));
    public static readonly CommandDef ArchiveProduct = Custom("ArchiveProduct", null, ["ProductArchived"], transition: new TransitionDef("status", ["Active"], "Discontinued"));
    public static readonly CommandDef PingProduct = Custom("PingProduct", "AddOne", ["Ping"]);
    public static readonly CommandDef PongProduct = Custom("PongProduct", "AddOne", ["Pong"]);

    public static readonly CommandDef DeleteProduct =
        new("DeleteProduct", "catalogue", "Catalogue.Product", CommandKind.Delete, null, null, [], [], [], emits: ["Catalogue.ProductDeleted"]);

    public static readonly CommandDef CreateAudit =
        new("CreateAudit", "catalogue", "Catalogue.Audit", CommandKind.Create, null, null, [], [], [], emits: ["Catalogue.AuditCreated"]);

    private static EventDef Event(string name, params (string Name, FieldType Type)[] fields) =>
        new(name, "catalogue", fields.Select(f => new EventFieldDef(f.Name, f.Type)).ToList());

    public static IReadOnlyList<EventDef> Events { get; } =
    [
        Event("ProductRepriced", ("sku", FieldType.String), ("price", FieldType.Decimal), ("percent", FieldType.Decimal)),
        Event("ProductNoted", ("sku", FieldType.String), ("status", FieldType.String)),
        Event("ProductArchived", ("sku", FieldType.String)),
        Event("ProductDeleted", ("sku", FieldType.String), ("price", FieldType.Decimal), ("status", FieldType.String)),
        Event("Ping", ("sku", FieldType.String)),
        Event("Pong", ("sku", FieldType.String)),
        Event("AuditCreated", ("text", FieldType.String)),
    ];

    private static ContractDef Handler(string name) => new(name, "catalogue", MetaKind.CommandHandler, "Catalogue.Product", null, []);

    /// <summary>The fixture model with <paramref name="subs"/> as its subscribers (and their event handler contracts),
    /// each feature's in the given order.</summary>
    public static AppModel Build(params Sub[] subs)
    {
        FeatureDef Feature(string name, string qualifier, IReadOnlyList<EntityDef> entities, IReadOnlyList<CommandDef> commands,
            IReadOnlyList<ContractDef> contracts, IReadOnlyList<EventDef> events)
        {
            var own = subs.Where(s => s.Feature == name).ToList();
            return new FeatureDef(name, qualifier, entities, [])
            {
                Commands = commands,
                Contracts = [.. contracts, .. own.Select(s => new ContractDef(s.Handler, name, MetaKind.EventHandler, "", null, [], s.Event))],
                Events = events,
                Subscribers = own.Select(s => new SubscriberDef(s.Event, qualifier + "." + s.Handler, name)).ToList(),
            };
        }

        return new AppModel("backoffice", "Back office",
        [
            Feature("catalogue", "Catalogue", [Product, PriceChange, Tag, Audit, Note],
                [RepriceProduct, NoteProduct, DiscontinueProduct, ArchiveProduct, PingProduct, PongProduct, DeleteProduct, CreateAudit],
                [Handler("ApplyPriceChange"), Handler("NoChange"), Handler("AddOne")], Events),
            Feature("inventory", "Inventory", [StockNote], [], [], []),
        ],
        [new DataSourceDef("default", "postgresql", null)]);
    }

    /// <summary>Every contract of <paramref name="model"/> bound to its in-test implementation, behind a counter.</summary>
    public static CountingInvoker Invoker(AppModel model, params Sub[] subs)
    {
        var implementations = new Dictionary<string, object>
        {
            ["Catalogue.ApplyPriceChange"] = new EventImpls.ApplyPriceChange(),
            ["Catalogue.NoChange"] = new EventImpls.NoChange(),
            ["Catalogue.AddOne"] = new EventImpls.AddOne(),
        };
        foreach (var s in subs) implementations[Naming.PascalCase(s.Feature) + "." + s.Handler] = s.Impl;
        return new CountingInvoker(new InProcessInvoker(
            model.Contracts.Select(c => new BoundContract(SchemaMap.Contract(c, model), implementations[c.QualifiedName]))));
    }

    public static CommandResult Run(Db db, AppModel model, IExtensionInvoker? invoker, CommandDef command, long id, string input = "{}") =>
        new CommandService(db.Provider, model, null, invoker).Run(command, id, Json(input), Caller.Unrestricted);

    public static RecordService Records(Db db, AppModel model, IExtensionInvoker? invoker) => new(db.Provider, model, invoker);

    /// <summary>The schema from the provider's DDL.</summary>
    public static void CreateTables(IDialectProvider provider, Func<DbConnection> open)
    {
        using var c = open();
        foreach (var e in Entities)
            TestSupport.Exec(c, string.Join("\n", SchemaOperation.ForNewEntity(e).Select(provider.Ddl.Render)));
    }

    /// <summary>The stored value of one column, typed through the provider's value converter.</summary>
    public static object? Column(Db db, EntityDef entity, long id, string field)
    {
        var f = entity.Field(field)!;
        using var c = db.Open();
        var raw = c.ExecuteScalar($"SELECT \"{f.Column}\" FROM \"{entity.Table}\" WHERE \"id\" = {id}");
        return db.Provider.Values.FromDb(f, raw is DBNull ? null : raw);
    }

    /// <summary>Every row of <paramref name="entity"/> (deleted ones included), by id.</summary>
    public static long Count(Db db, EntityDef entity)
    {
        using var c = db.Open();
        return Convert.ToInt64(c.ExecuteScalar($"SELECT COUNT(*) FROM \"{entity.Table}\""), CultureInfo.InvariantCulture);
    }

    /// <summary>The text column of every row of <paramref name="entity"/> in id order.</summary>
    public static List<string> Texts(Db db, EntityDef entity)
    {
        using var c = db.Open();
        return c.Query<string>($"SELECT \"text\" FROM \"{entity.Table}\" ORDER BY \"id\"").ToList();
    }

    /// <summary>A row inserted with IWriteBuilder.Insert only (no service, no handler, no event).</summary>
    public static long Insert(Db db, EntityDef entity, params (string Field, object? Value)[] values)
    {
        var stored = values.ToDictionary(v => v.Field, v => db.Provider.Values.ToDb(entity.Field(v.Field)!, v.Value));
        var insert = db.Provider.Writes.Insert(entity, stored);
        using var c = db.Open();
        return Convert.ToInt64(c.ExecuteScalar(insert.Sql, new DynamicParameters(insert.Parameters)), CultureInfo.InvariantCulture);
    }

    public static long Product_(Db db, string sku, decimal price, string status = "Active", decimal? percent = null) =>
        Insert(db, Product, ("sku", sku), ("name", "OLED"), ("price", price), ("percent", percent), ("status", status));

    public static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    /// <summary>A command result as text, the same on every provider: status, then each error.</summary>
    public static string Shown(CommandResult r) =>
        r.Status + ": " + string.Join(" | ", r.Errors.Select(e => $"{e.Field ?? "null"}/{e.Code}/{e.Message}"));
}

internal static class EventScenarios
{
    private static IEnumerable<string> Contracts(CountingInvoker invoker) => invoker.Calls.Select(c => c.Contract);

    private static EventShop.Sub Sub(string handler, string @event, EventImpls.Fn impl, string feature = "catalogue") =>
        new(feature, handler, "Catalogue." + @event, impl);

    private static EventImpls.Fn Fn(string name, List<string> log, Func<EventRecord, SubscriberResult>? handle = null) =>
        new(name, log, handle ?? (_ => SubscriberResult.Ok));

    private static Dictionary<string, object?> V(params (string Name, object? Value)[] values) =>
        values.ToDictionary(v => v.Name, v => v.Value);

    /// <summary>domain-events "Payload of ProductRepriced": source Catalogue.Product and the id, sku TV-55, price 110.00
    /// (after the handler) and percent 10 from the input, not the product's own percent 99.</summary>
    public static void Payload_of_ProductRepriced(EventShop.Db db)
    {
        var id = EventShop.Product_(db, "TV-55", 100.00m, percent: 99m);
        var log = new List<string>();
        var spy = Fn("RecordPriceChange", log);
        var subs = new[] { Sub("RecordPriceChange", "ProductRepriced", spy) };
        var model = EventShop.Build(subs);
        var invoker = EventShop.Invoker(model, subs);

        var r = EventShop.Run(db, model, invoker, EventShop.RepriceProduct, id, """{"percent": 10}""");

        Assert.Equal(CommandStatus.Ok, r.Status);
        var e = Assert.Single(spy.Seen);
        Assert.Equal("Catalogue.ProductRepriced", e.Event);
        Assert.Equal("Catalogue.Product", e.SourceEntity);
        Assert.Equal(id, e.SourceId);
        Assert.Equal("TV-55", e.Get<string>("sku"));
        Assert.Equal(110.00m, e.Get<decimal>("price"));
        Assert.Equal(10m, e.Get<decimal>("percent"));
        // The subscriber input on the wire (extension-sdk D5).
        Assert.Equal($$$"""{"event":"Catalogue.ProductRepriced","source":{"entity":"Catalogue.Product","id":{{{id}}}},"fields":{"sku":"TV-55","price":110.00,"percent":10}}""",
            invoker.Calls.Single(c => c.Contract == "Catalogue.RecordPriceChange").Input);
        // The handler ran before the event fired.
        Assert.Equal(["Catalogue.ApplyPriceChange", "Catalogue.RecordPriceChange"], Contracts(invoker));
    }

    /// <summary>domain-events "Event payload at run time": a delete fills its fields from the record before the delete.</summary>
    public static void Delete_fills_from_the_record_before_the_delete(EventShop.Db db)
    {
        var id = EventShop.Product_(db, "TV-55", 100.00m);
        var spy = Fn("OnDeleted", []);
        var subs = new[] { Sub("OnDeleted", "ProductDeleted", spy) };
        var model = EventShop.Build(subs);

        var r = EventShop.Records(db, model, EventShop.Invoker(model, subs)).Delete(EventShop.Product, id);

        Assert.Equal(DeleteStatus.Deleted, r.Status);
        var e = Assert.Single(spy.Seen);
        Assert.Equal(id, e.SourceId);
        Assert.Equal("TV-55", e.Get<string>("sku"));
        Assert.Equal(100.00m, e.Get<decimal>("price"));
        Assert.Equal("Active", e.Get<string>("status"));
    }

    /// <summary>domain-events "Plain update fires nothing": Product has no explicit kind: update command.</summary>
    public static void Plain_update_fires_nothing(EventShop.Db db)
    {
        var id = EventShop.Product_(db, "TV-55", 100.00m);
        var spy = Fn("RecordPriceChange", []);
        var subs = new[] { Sub("RecordPriceChange", "ProductRepriced", spy) };
        var model = EventShop.Build(subs);
        var invoker = EventShop.Invoker(model, subs);

        var r = EventShop.Records(db, model, invoker).Update(EventShop.Product, id,
            EventShop.Json("""{"sku": "TV-55", "name": "OLED", "price": "120.00"}"""));

        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        Assert.Equal(120.00m, EventShop.Column(db, EventShop.Product, id, "price"));
        Assert.Empty(spy.Seen);
        Assert.Empty(invoker.Calls);
    }

    /// <summary>domain-events "Refused command fires nothing": RepriceProduct on a Draft product is notAvailable.</summary>
    public static void Refused_command_fires_nothing(EventShop.Db db)
    {
        var id = EventShop.Product_(db, "TV-55", 100.00m, status: "Draft");
        var spy = Fn("RecordPriceChange", []);
        var subs = new[] { Sub("RecordPriceChange", "ProductRepriced", spy) };
        var model = EventShop.Build(subs);
        var invoker = EventShop.Invoker(model, subs);

        var r = EventShop.Run(db, model, invoker, EventShop.RepriceProduct, id, """{"percent": 10}""");

        Assert.Equal(CommandStatus.NotAvailable, r.Status);
        Assert.Equal("notAvailable", Assert.Single(r.Errors).Code);
        Assert.Empty(spy.Seen);
        Assert.Empty(invoker.Calls);

        // A command refused by its input fires nothing either.
        var active = EventShop.Product_(db, "TV-56", 100.00m);
        Assert.Equal(CommandStatus.Invalid, EventShop.Run(db, model, invoker, EventShop.RepriceProduct, active, """{"percent": 500}""").Status);
        Assert.Empty(spy.Seen);
    }

    /// <summary>domain-events "Events fire only when emitted": NoteProduct emits ProductNoted, then ProductRepriced, each
    /// once and in that order.</summary>
    public static void Events_fire_once_each_in_emits_order(EventShop.Db db)
    {
        var id = EventShop.Product_(db, "TV-55", 100.00m, status: "Draft");
        var log = new List<string>();
        var noted = Fn("OnNoted", log);
        var repriced = Fn("OnRepriced", log);
        // Declared in the other order: the emits order decides.
        var subs = new[] { Sub("OnRepriced", "ProductRepriced", repriced), Sub("OnNoted", "ProductNoted", noted) };
        var model = EventShop.Build(subs);

        var r = EventShop.Run(db, model, EventShop.Invoker(model, subs), EventShop.NoteProduct, id, """{"percent": 5}""");

        Assert.Equal(CommandStatus.Ok, r.Status);
        Assert.Equal(["OnNoted", "OnRepriced"], log);
        Assert.Equal("Draft", Assert.Single(noted.Seen).Get<string>("status"));
        Assert.Equal(5m, Assert.Single(repriced.Seen).Get<decimal>("percent"));
    }

    /// <summary>D8 wiring: a command with emits but no subscribers fires without an invoker; with subscribers and no
    /// invoker it throws <see cref="InvalidOperationException"/> before writing.</summary>
    public static void Emits_without_subscribers_needs_no_invoker(EventShop.Db db)
    {
        var id = EventShop.Product_(db, "TV-55", 100.00m);

        var r = EventShop.Run(db, EventShop.Build(), null, EventShop.ArchiveProduct, id);
        Assert.Equal(CommandStatus.Ok, r.Status);
        Assert.Equal("Discontinued", EventShop.Column(db, EventShop.Product, id, "status"));

        var other = EventShop.Product_(db, "TV-56", 100.00m);
        var withSubscriber = EventShop.Build(Sub("OnArchived", "ProductArchived", Fn("OnArchived", [])));
        var e = Assert.Throws<InvalidOperationException>(() => EventShop.Run(db, withSubscriber, null, EventShop.ArchiveProduct, other));
        Assert.Contains("Catalogue.ProductArchived has the subscriber Catalogue.OnArchived", e.Message);
        Assert.Equal("Active", EventShop.Column(db, EventShop.Product, other, "status"));
    }

    /// <summary>The sample's RecordPriceChange: a PriceChange for the source product with the event's price and percent.</summary>
    private static EventImpls.Fn RecordPriceChange(List<string> log, bool withPrice = true) => Fn("RecordPriceChange", log, e =>
        SubscriberResult.Ok.Create("PriceChange", withPrice
            ? V(("product", e.SourceId), ("price", e.Get<decimal>("price")), ("percent", e.Get<decimal>("percent")))
            : V(("product", e.SourceId), ("percent", e.Get<decimal>("percent")))));

    /// <summary>event-subscribers "Price change recorded with the reprice": 100.00 by 10 percent; a PriceChange for the
    /// product with price 110.00 and percent 10.00 is live, committed with the reprice.</summary>
    public static void Price_change_recorded_with_the_reprice(EventShop.Db db)
    {
        var id = EventShop.Product_(db, "TV-55", 100.00m);
        var subs = new[] { Sub("RecordPriceChange", "ProductRepriced", RecordPriceChange([])) };
        var model = EventShop.Build(subs);
        var invoker = EventShop.Invoker(model, subs);

        var r = EventShop.Run(db, model, invoker, EventShop.RepriceProduct, id, """{"percent": 10}""");

        Assert.Equal(CommandStatus.Ok, r.Status);
        Assert.Equal(110.00m, r.Record!["price"]);
        var list = EventShop.Records(db, model, invoker).List(EventShop.PriceChange, new ListRequest());
        var change = Assert.Single(list.Items);
        Assert.Equal(id, ((RefValue)change["product"]!).Id.AsInt64());
        Assert.Equal("110.00", RecordJson.Format(EventShop.PriceChange.Field("price")!, change["price"]));
        Assert.Equal("10.00", RecordJson.Format(EventShop.PriceChange.Field("percent")!, change["percent"]));
    }

    /// <summary>event-subscribers "Write through the pipeline": a PriceChange without its required price is one
    /// subscriber error naming the subscriber, Price change and "Price is required.", and nothing is written.</summary>
    public static void Write_through_the_pipeline(EventShop.Db db)
    {
        var id = EventShop.Product_(db, "TV-55", 100.00m);
        var subs = new[] { Sub("RecordPriceChange", "ProductRepriced", RecordPriceChange([], withPrice: false)) };
        var model = EventShop.Build(subs);

        var r = EventShop.Run(db, model, EventShop.Invoker(model, subs), EventShop.RepriceProduct, id, """{"percent": 10}""");

        Assert.Equal(CommandStatus.Invalid, r.Status);
        Assert.Equal([new FieldError(null, "subscriber", "Catalogue.RecordPriceChange could not create Price change: Price is required.")], r.Errors);
        Assert.Equal(100.00m, EventShop.Column(db, EventShop.Product, id, "price"));
        Assert.Equal(0, EventShop.Count(db, EventShop.PriceChange));

        // A value for the id goes through the same create path: the field rules refuse it.
        var withId = new[] { Sub("RecordPriceChange", "ProductRepriced", Fn("RecordPriceChange", [], e =>
            SubscriberResult.Ok.Create("Tag", V(("id", 5L), ("code", "X"))))) };
        var idModel = EventShop.Build(withId);
        var refused = EventShop.Run(db, idModel, EventShop.Invoker(idModel, withId), EventShop.RepriceProduct, id, """{"percent": 10}""");
        Assert.Equal(CommandStatus.Invalid, refused.Status);
        var error = Assert.Single(refused.Errors);
        Assert.Equal((null, "subscriber"), (error.Field, error.Code));
        Assert.StartsWith("Catalogue.RecordPriceChange could not create Tag: ", error.Message);
        Assert.Equal(0, EventShop.Count(db, EventShop.Tag));
    }

    /// <summary>event-subscribers "Command run by a subscriber": DiscontinueProduct on the Draft source product is refused;
    /// the subscriber error wraps the notAvailable message, and nothing is written.</summary>
    public static void Command_run_by_a_subscriber(EventShop.Db db)
    {
        var id = EventShop.Product_(db, "TV-55", 100.00m, status: "Draft");
        var subs = new[] { Sub("DiscontinueNoted", "ProductNoted", Fn("DiscontinueNoted", [], e =>
            SubscriberResult.Ok.Create("Note", V(("text", "noted"))).Run("DiscontinueProduct", e.SourceId))) };
        var model = EventShop.Build(subs);

        var r = EventShop.Run(db, model, EventShop.Invoker(model, subs), EventShop.NoteProduct, id, """{"percent": 5}""");

        Assert.Equal(CommandStatus.Invalid, r.Status);
        Assert.Equal([new FieldError(null, "subscriber",
            $"Catalogue.DiscontinueNoted could not run Discontinue product on Product {id}: Discontinue product is not available for Product {id} in state Draft.")],
            r.Errors);
        Assert.Equal(0, EventShop.Count(db, EventShop.Note));
        Assert.Equal("Draft", EventShop.Column(db, EventShop.Product, id, "status"));

        // On an Active product the same subscriber's run goes through.
        var active = EventShop.Product_(db, "TV-56", 100.00m);
        Assert.Equal(CommandStatus.Ok, EventShop.Run(db, model, EventShop.Invoker(model, subs), EventShop.NoteProduct, active, """{"percent": 5}""").Status);
        Assert.Equal("Discontinued", EventShop.Column(db, EventShop.Product, active, "status"));
        Assert.Equal(["noted"], EventShop.Texts(db, EventShop.Note));
    }

    /// <summary>event-subscribers "Subscribers run in the command's transaction": features in manifest order, then
    /// declaration order, each subscriber's writes applied before the next one runs.</summary>
    public static void Subscribers_run_in_model_order_across_two_features(EventShop.Db db)
    {
        var id = EventShop.Product_(db, "TV-55", 100.00m);
        var log = new List<string>();
        EventImpls.Fn Writes(string name, string entity) =>
            Fn(name, log, _ => SubscriberResult.Ok.Create(entity, V(("text", name))));
        // inventory's subscriber is listed first here, but catalogue comes first in the manifest.
        var subs = new[]
        {
            Sub("InventoryNote", "ProductRepriced", Writes("InventoryNote", "StockNote"), feature: "inventory"),
            Sub("SecondNote", "ProductRepriced", Writes("SecondNote", "Note")),
            Sub("FirstNote", "ProductRepriced", Writes("FirstNote", "Note")),
        };
        var model = EventShop.Build(subs);

        var r = EventShop.Run(db, model, EventShop.Invoker(model, subs), EventShop.RepriceProduct, id, """{"percent": 10}""");

        Assert.Equal(CommandStatus.Ok, r.Status);
        Assert.Equal(["Catalogue.SecondNote", "Catalogue.FirstNote", "Inventory.InventoryNote"],
            model.SubscribersOf("Catalogue.ProductRepriced").Select(s => s.Handler));
        Assert.Equal(["SecondNote", "FirstNote", "InventoryNote"], log);
        Assert.Equal(["SecondNote", "FirstNote"], EventShop.Texts(db, EventShop.Note));
        Assert.Equal(["InventoryNote"], EventShop.Texts(db, EventShop.StockNote));
    }

    /// <summary>event-subscribers "Subscriber throws": an extension failure naming the subscriber (500 at the endpoint),
    /// the price unchanged, no PriceChange stored, and the failure text (for the log) holds boom.</summary>
    public static void Subscriber_throws(EventShop.Db db)
    {
        var id = EventShop.Product_(db, "TV-55", 100.00m);
        var subs = new[] { Sub("RecordPriceChange", "ProductRepriced", Fn("RecordPriceChange", [], _ => throw new InvalidOperationException("boom"))) };
        var model = EventShop.Build(subs);

        var e = Assert.Throws<ExtensionFailedException>(() =>
            EventShop.Run(db, model, EventShop.Invoker(model, subs), EventShop.RepriceProduct, id, """{"percent": 10}"""));

        Assert.Equal("Catalogue.RecordPriceChange", e.Contract);
        Assert.Equal("Catalogue.RecordPriceChange failed.", e.PublicMessage);
        Assert.Equal("Contract 'Catalogue.RecordPriceChange' failed: boom", e.Failure);
        Assert.Equal(100.00m, EventShop.Column(db, EventShop.Product, id, "price"));
        Assert.Equal(0, EventShop.Count(db, EventShop.PriceChange));
    }

    /// <summary>event-subscribers "Subscriber refuses": one subscriber error with the refusal, the reprice rolled back and
    /// the writes of an earlier subscriber too.</summary>
    public static void Subscriber_refuses(EventShop.Db db)
    {
        var id = EventShop.Product_(db, "TV-55", 100.00m);
        var log = new List<string>();
        var subs = new[]
        {
            Sub("RecordPriceChange", "ProductRepriced", RecordPriceChange(log)),
            Sub("FreezePrices", "ProductRepriced", Fn("FreezePrices", log, _ => SubscriberResult.Fail("Prices are frozen."))),
            Sub("NeverRuns", "ProductRepriced", Fn("NeverRuns", log)),
        };
        var model = EventShop.Build(subs);

        var r = EventShop.Run(db, model, EventShop.Invoker(model, subs), EventShop.RepriceProduct, id, """{"percent": 10}""");

        Assert.Equal(CommandStatus.Invalid, r.Status);
        Assert.Equal([new FieldError(null, "subscriber", "Prices are frozen.")], r.Errors);
        Assert.Equal(["RecordPriceChange", "FreezePrices"], log);
        Assert.Equal(100.00m, EventShop.Column(db, EventShop.Product, id, "price"));
        Assert.Equal(0, EventShop.Count(db, EventShop.PriceChange));
    }

    /// <summary>event-subscribers "Two levels": the subscriber on A (ProductRepriced) creates an Audit, whose explicit
    /// CreateAudit emits B (AuditCreated); the subscriber on B writes before A's next write, and all commit together.</summary>
    public static void Two_levels(EventShop.Db db)
    {
        var id = EventShop.Product_(db, "TV-55", 100.00m);
        var log = new List<string>();
        var onB = Fn("OnAuditCreated", log, e => SubscriberResult.Ok.Create("Note", V(("text", "after " + e.Get<string>("text")))));
        var subs = new[]
        {
            Sub("OnRepriced", "ProductRepriced", Fn("OnRepriced", log, _ =>
                SubscriberResult.Ok.Create("Audit", V(("text", "repriced"))).Create("Note", V(("text", "second write"))))),
            Sub("OnAuditCreated", "AuditCreated", onB),
        };
        var model = EventShop.Build(subs);
        var invoker = EventShop.Invoker(model, subs);

        var r = EventShop.Run(db, model, invoker, EventShop.RepriceProduct, id, """{"percent": 10}""");

        Assert.Equal(CommandStatus.Ok, r.Status);
        Assert.Equal(["OnRepriced", "OnAuditCreated"], log);
        Assert.Equal(["after repriced", "second write"], EventShop.Texts(db, EventShop.Note));
        Assert.Equal(["repriced"], EventShop.Texts(db, EventShop.Audit));
        var b = Assert.Single(onB.Seen);
        Assert.Equal("Catalogue.Audit", b.SourceEntity);
        Assert.Equal(1L, b.SourceId);
        Assert.Equal(110.00m, EventShop.Column(db, EventShop.Product, id, "price"));
    }

    /// <summary>event-subscribers "Events nested too deep": OnPing runs PongProduct, OnPong runs PingProduct; the sixth
    /// level fails naming the chain and the limit of 5 levels, and nothing is written.</summary>
    public static void Events_nested_too_deep(EventShop.Db db)
    {
        var id = EventShop.Product_(db, "TV-55", 100.00m);
        var log = new List<string>();
        var subs = new[]
        {
            Sub("OnPing", "Ping", Fn("OnPing", log, e => SubscriberResult.Ok.Run("PongProduct", e.SourceId))),
            Sub("OnPong", "Pong", Fn("OnPong", log, e => SubscriberResult.Ok.Run("PingProduct", e.SourceId))),
        };
        var model = EventShop.Build(subs);

        var e = Assert.Throws<ExtensionFailedException>(() =>
            EventShop.Run(db, model, EventShop.Invoker(model, subs), EventShop.PingProduct, id));

        Assert.Equal("Catalogue.OnPing", e.Contract);
        Assert.Equal("Contract 'Catalogue.OnPing' failed: events nest deeper than 5 levels: " +
            "Catalogue.Ping → Catalogue.Pong → Catalogue.Ping → Catalogue.Pong → Catalogue.Ping → Catalogue.Pong", e.Failure);
        Assert.Equal(["OnPing", "OnPong", "OnPing", "OnPong", "OnPing"], log);
        Assert.Equal(100.00m, EventShop.Column(db, EventShop.Product, id, "price"));
    }

    /// <summary>The response of "Rollback on PostgreSQL", the same text on every provider.</summary>
    public const string UniqueResponse =
        "Invalid: null/subscriber/Catalogue.RecordPriceChange could not create Tag: Code is already used.";

    /// <summary>event-subscribers "Rollback on PostgreSQL" (and the same on SQLite): the subscriber's first write (a
    /// PriceChange) succeeds, its second breaks Tag.code; the response is <see cref="UniqueResponse"/> and neither the
    /// reprice nor any subscriber row is stored.</summary>
    public static void Rollback_on_a_unique_violation(EventShop.Db db)
    {
        var id = EventShop.Product_(db, "TV-55", 100.00m);
        EventShop.Insert(db, EventShop.Tag, ("code", "TV-55"));
        var subs = new[] { Sub("RecordPriceChange", "ProductRepriced", Fn("RecordPriceChange", [], e =>
            SubscriberResult.Ok
                .Create("PriceChange", V(("product", e.SourceId), ("price", e.Get<decimal>("price")), ("percent", e.Get<decimal>("percent"))))
                .Create("Tag", V(("code", e.Get<string>("sku")))))) };
        var model = EventShop.Build(subs);

        var r = EventShop.Run(db, model, EventShop.Invoker(model, subs), EventShop.RepriceProduct, id, """{"percent": 10}""");

        Assert.Equal(UniqueResponse, EventShop.Shown(r));
        Assert.Equal(100.00m, EventShop.Column(db, EventShop.Product, id, "price"));
        Assert.Equal(0, EventShop.Count(db, EventShop.PriceChange));
        Assert.Equal(1, EventShop.Count(db, EventShop.Tag));

        // The connection is usable afterwards: the same reprice with a free code commits everything.
        var other = EventShop.Product_(db, "TV-56", 100.00m);
        var ok = EventShop.Run(db, model, EventShop.Invoker(model, subs), EventShop.RepriceProduct, other, """{"percent": 10}""");
        Assert.Equal(CommandStatus.Ok, ok.Status);
        Assert.Equal(1, EventShop.Count(db, EventShop.PriceChange));
        Assert.Equal(2, EventShop.Count(db, EventShop.Tag));
    }
}
