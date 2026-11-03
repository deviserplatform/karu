using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Dapper;
using Karu.Data.Commands;
using Karu.Data.Dialect;
using Karu.Data.Records;
using Karu.Data.Schema;
using Karu.Extensions;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using MetaKind = Karu.Metamodel.ContractKind;

namespace Karu.Data.PostgreSql.Tests.Records;

/// <summary>
/// add-handlers-and-events group 6 on PostgreSQL: the port of the SQLite HandlerTests, with the same code-built model,
/// data and expectations (HandlerShop, HandlerImpls and HandlerScenarios are copied from there; keep the copies in
/// step). Each test runs in a fresh schema. Reprice_by_a_negative_percent is command-handlers "Reprice on PostgreSQL"
/// (price 1137.49, the response text equal to SQLite's) with a refused handler leaving no change.
/// </summary>
public class HandlerTests : IDisposable
{
    private readonly PgSchema _schema = new();

    /// <summary>xUnit does not construct the class for a skipped [PostgresFact], so the schema needs no guard.</summary>
    public HandlerTests() => HandlerShop.CreateTables(_schema.Provider, _schema.Open);

    public void Dispose() => _schema.Dispose();

    private HandlerShop.Db D => new(_schema.Provider, _schema.Open);

    // 6.1 Custom commands with a handler.
    [PostgresFact] public void Rules_guard_the_handler() => HandlerScenarios.Rules_guard_the_handler(D);
    [PostgresFact] public void Handler_sees_sets_and_input() => HandlerScenarios.Handler_sees_sets_and_input(D);
    [PostgresFact] public void Reprice_an_active_product() => HandlerScenarios.Reprice_an_active_product(D);
    [PostgresFact] public void Changed_record_breaks_an_entity_rule() => HandlerScenarios.Changed_record_breaks_an_entity_rule(D);
    [PostgresFact] public void Handler_refuses() => HandlerScenarios.Handler_refuses(D);
    [PostgresFact] public void Receive_stock() => HandlerScenarios.Receive_stock(D);
    [PostgresFact] public void Handler_without_an_invoker_throws() => HandlerScenarios.Handler_without_an_invoker_throws(D);

    // 6.2 Engine checks of changes.
    [PostgresFact] public void Handler_sets_the_state_field() => HandlerScenarios.Handler_sets_the_state_field(D);
    [PostgresFact] public void Change_breaks_a_field_rule() => HandlerScenarios.Change_breaks_a_field_rule(D);
    [PostgresFact] public void Change_to_a_missing_reference() => HandlerScenarios.Change_to_a_missing_reference(D);
    [PostgresFact] public void Stored_calculations_follow_the_changed_price() => HandlerScenarios.Stored_calculations_follow_the_changed_price(D);

    // 6.3 Standard commands.
    [PostgresFact] public void Create_handler_fills_a_field() => HandlerScenarios.Create_handler_fills_a_field(D);
    [PostgresFact] public void Update_handler_changes_the_record() => HandlerScenarios.Update_handler_changes_the_record(D);
    [PostgresFact] public void Delete_handler_refuses() => HandlerScenarios.Delete_handler_refuses(D);
    [PostgresFact] public void Delete_handler_change_is_an_extension_failure() => HandlerScenarios.Delete_handler_change_is_an_extension_failure(D);

    // 6.4 Reprice on PostgreSQL (the same expectations as on SQLite).
    [PostgresFact] public void Reprice_by_a_negative_percent() => HandlerScenarios.Reprice_by_a_negative_percent(D);
}

/// <summary>Calculations, rules and command handlers used by the handler tests, bound with <see cref="InProcessInvoker"/>.</summary>
internal static class HandlerImpls
{
    public sealed class IsPremium : Calculation<bool?>
    {
        public override bool? Calculate(EntityRecord record) =>
            record.Get<decimal?>("price") is { } price ? price >= 1000m : null;
    }

    public sealed class ProductLabel : Calculation<string>
    {
        public override string Calculate(EntityRecord record) => $"{record.Get<string>("sku")} {record.Get<string>("name")}";
    }

    public sealed class PremiumNeedsWarranty : Rule
    {
        public override RuleResult Check(EntityRecord record) =>
            record.Get<bool?>("premium") == true && (record.Get<int?>("warrantyMonths") ?? 0) < 12
                ? RuleResult.Fail("warrantyMonths", "Premium products need at least 12 warranty months.")
                : RuleResult.Ok;
    }

    public sealed class HasDescription : Rule
    {
        public override RuleResult Check(EntityRecord record) =>
            record.Get<string>("name").Length < 3
                ? RuleResult.Fail("name", "Name must be at least 3 characters long.")
                : RuleResult.Ok;
    }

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

    /// <summary>Accepts without changes, and keeps every record and input it was given.</summary>
    public sealed class Spy : CommandHandler
    {
        public List<(EntityRecord Record, EntityRecord Input)> Seen { get; } = [];

        public override HandlerResult Handle(EntityRecord record, EntityRecord input)
        {
            Seen.Add((record, input));
            return HandlerResult.Ok;
        }
    }

    public sealed class RefusesPrice : CommandHandler
    {
        public override HandlerResult Handle(EntityRecord record, EntityRecord input) =>
            HandlerResult.Fail("price", "Price changes need a reason.");
    }

    public sealed class SetsStatus : CommandHandler
    {
        public override HandlerResult Handle(EntityRecord record, EntityRecord input) => HandlerResult.Ok.Set("status", "Active");
    }

    public sealed class SetsNegativePrice : CommandHandler
    {
        public override HandlerResult Handle(EntityRecord record, EntityRecord input) => HandlerResult.Ok.Set("price", -1m);
    }

    public sealed class SetsMissingBrand : CommandHandler
    {
        public override HandlerResult Handle(EntityRecord record, EntityRecord input) => HandlerResult.Ok.Set("brand", 99L);
    }

    /// <summary>The pilot's ApplyStockMovement: onHand plus the received quantity.</summary>
    public sealed class ApplyStockMovement : CommandHandler
    {
        public override HandlerResult Handle(EntityRecord record, EntityRecord input) =>
            HandlerResult.Ok.Set("onHand", record.Get<int>("onHand") + input.Get<int>("quantity"));
    }

    /// <summary>Create handler: warrantyMonths 24 when the body leaves it at 0.</summary>
    public sealed class FillWarranty : CommandHandler
    {
        public override HandlerResult Handle(EntityRecord record, EntityRecord input) =>
            (record.Get<int?>("warrantyMonths") ?? 0) == 0 ? HandlerResult.Ok.Set("warrantyMonths", 24) : HandlerResult.Ok;
    }

    /// <summary>Update handler: the name in capitals.</summary>
    public sealed class NameInCaps : CommandHandler
    {
        public override HandlerResult Handle(EntityRecord record, EntityRecord input) =>
            HandlerResult.Ok.Set("name", record.Get<string>("name").ToUpperInvariant());
    }

    /// <summary>Delete handler: refuses a sku starting with KEEP, changes the name of one starting with CHG (not
    /// allowed), accepts the rest.</summary>
    public sealed class GuardDelete : CommandHandler
    {
        public override HandlerResult Handle(EntityRecord record, EntityRecord input)
        {
            var sku = record.Get<string>("sku");
            if (sku.StartsWith("KEEP", StringComparison.Ordinal)) return HandlerResult.Fail(null, "Kept products cannot be deleted.");
            if (sku.StartsWith("CHG", StringComparison.Ordinal)) return HandlerResult.Ok.Set("name", "Changed");
            return HandlerResult.Ok;
        }
    }
}

/// <summary>The handler fixture: Brand; Product (stored premium, label not stored, a lifecycle, the entity rule
/// PremiumNeedsWarranty, and the explicit CreateProduct, UpdateProduct and DeleteProduct with handlers); StockItem with
/// the handler-only ReceiveStock; and custom Product commands, one per handler behaviour.</summary>
internal static class HandlerShop
{
    internal sealed record Db(IDialectProvider Provider, Func<DbConnection> Open);

    /// <summary>The clock of <c>$now</c> in DecideProduct.</summary>
    public static readonly DateTime Now = new(2026, 11, 3, 10, 0, 0, DateTimeKind.Utc);

    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(Now);
    }

    private static FieldDef F(string entity, string name, FieldType type, bool required = false, bool unique = false,
        IReadOnlyList<string>? values = null, bool readOnly = false, string? defaultValue = null, decimal? min = null) =>
        new(name, type, Naming.Column(name), Label.ForField("catalogue", entity, name), required: required, unique: unique,
            min: min, enumValues: values, readOnly: readOnly, defaultValue: defaultValue, precision: 12, scale: 2);

    private static FieldDef C(string entity, string name, FieldType type, string contract, bool stored) =>
        new(name, type, Naming.Column(name), Label.ForField("catalogue", entity, name), readOnly: true,
            precision: 12, scale: 2, computed: "Catalogue." + contract, stored: stored);

    public static EntityDef Brand { get; } = new("catalogue", "Brand", [F("Brand", "name", FieldType.String, required: true)]);

    public static EntityDef Product { get; } = new("catalogue", "Product",
    [
        F("Product", "sku", FieldType.String, required: true, unique: true),
        F("Product", "name", FieldType.String, required: true),
        F("Product", "price", FieldType.Decimal, min: 0),
        F("Product", "warrantyMonths", FieldType.Int),
        F("Product", "status", FieldType.Enum, required: true, values: ["Draft", "Active", "Discontinued"], readOnly: true, defaultValue: "Draft"),
        new("brand", FieldType.Ref, Naming.ReferenceColumn("brand"), Label.ForField("catalogue", "Product", "brand"),
            target: new ReferenceTarget("Catalogue.Brand", Naming.Table("catalogue", "Brand"))),
        F("Product", "decidedAt", FieldType.DateTime),
        C("Product", "label", FieldType.String, "ProductLabel", stored: false),
        C("Product", "premium", FieldType.Bool, "IsPremium", stored: true),
    ])
    {
        StateMachines = [new StateMachineDef("status", [new StateMoves("Draft", ["Active"]), new StateMoves("Active", ["Discontinued"])])],
        Rules = ["Catalogue.PremiumNeedsWarranty"],
    };

    public static EntityDef StockItem { get; } = new("catalogue", "StockItem",
        [F("StockItem", "name", FieldType.String, required: true), F("StockItem", "onHand", FieldType.Int, required: true)]);

    public static IReadOnlyList<EntityDef> Entities { get; } = [Brand, Product, StockItem];

    private static FieldDef Percent(string command) =>
        new("percent", FieldType.Decimal, Naming.Column("percent"), Label.ForField("catalogue", command, "percent"),
            required: true, min: -50, max: 100, precision: 5, scale: 2);

    private static CommandDef Custom(string name, string handler, IReadOnlyList<FieldDef>? input = null, ConditionDef? availableWhen = null,
        IReadOnlyList<SetDef>? sets = null, string entity = "Catalogue.Product") =>
        new(name, "catalogue", entity, CommandKind.Custom, null, availableWhen, input ?? [], sets ?? [], [], handler: "Catalogue." + handler);

    private static CommandDef Standard(string name, CommandKind kind, string handler) =>
        new(name, "catalogue", "Catalogue.Product", kind, null, null, [], [], [], handler: "Catalogue." + handler);

    private static readonly ConditionDef Active = new CondCompare("status", CondOp.Eq, "Active");

    public static readonly CommandDef RepriceProduct = Custom("RepriceProduct", "ApplyPriceChange", [Percent("RepriceProduct")], Active);

    public static readonly CommandDef GuardedReprice = Custom("GuardedReprice", "ApplyPriceChange", [Percent("GuardedReprice")]) with
    {
        Rules = ["Catalogue.HasDescription"],
    };

    public static readonly CommandDef DecideProduct = Custom("DecideProduct", "Spy", [Percent("DecideProduct")],
        sets: [new SetDef("decidedAt", SetToken.Now)]);

    public static readonly CommandDef RefuseReprice = Custom("RefuseReprice", "RefusesPrice");
    public static readonly CommandDef ActivateByHandler = Custom("ActivateByHandler", "SetsStatus");
    public static readonly CommandDef BreakPrice = Custom("BreakPrice", "SetsNegativePrice");
    public static readonly CommandDef PointAtMissingBrand = Custom("PointAtMissingBrand", "SetsMissingBrand");

    public static readonly CommandDef ReceiveStock = Custom("ReceiveStock", "ApplyStockMovement",
        [new FieldDef("quantity", FieldType.Int, Naming.Column("quantity"), Label.ForField("catalogue", "ReceiveStock", "quantity"), required: true, min: 1)],
        entity: "Catalogue.StockItem");

    public static readonly CommandDef CreateProduct = Standard("CreateProduct", CommandKind.Create, "FillWarranty");
    public static readonly CommandDef UpdateProduct = Standard("UpdateProduct", CommandKind.Update, "NameInCaps");
    public static readonly CommandDef DeleteProduct = Standard("DeleteProduct", CommandKind.Delete, "GuardDelete");

    private static ContractDef Calc(string name, FieldType output) =>
        new(name, "catalogue", MetaKind.Calculation, "Catalogue.Product", output, []);

    private static ContractDef Rule(string name) => new(name, "catalogue", MetaKind.Rule, "Catalogue.Product", null, []);

    private static ContractDef Handler(string name, string input = "Product") =>
        new(name, "catalogue", MetaKind.CommandHandler, "Catalogue." + input, null, []);

    public static AppModel Model { get; } = new("backoffice", "Back office",
        [new FeatureDef("catalogue", "Catalogue", Entities, [])
        {
            Commands =
            [
                RepriceProduct, GuardedReprice, DecideProduct, RefuseReprice, ActivateByHandler, BreakPrice, PointAtMissingBrand,
                ReceiveStock, CreateProduct, UpdateProduct, DeleteProduct,
            ],
            Contracts =
            [
                Calc("IsPremium", FieldType.Bool),
                Calc("ProductLabel", FieldType.String),
                Rule("PremiumNeedsWarranty"),
                Rule("HasDescription"),
                Handler("ApplyPriceChange"),
                Handler("Spy"),
                Handler("RefusesPrice"),
                Handler("SetsStatus"),
                Handler("SetsNegativePrice"),
                Handler("SetsMissingBrand"),
                Handler("ApplyStockMovement", "StockItem"),
                Handler("FillWarranty"),
                Handler("NameInCaps"),
                Handler("GuardDelete"),
            ],
        }],
        [new DataSourceDef("default", "postgresql", null)]);

    /// <summary>Every contract of <see cref="Model"/> bound to its in-test implementation, behind a counter;
    /// <paramref name="spy"/> is the bound Spy handler.</summary>
    public static CountingInvoker Invoker(out HandlerImpls.Spy spy)
    {
        spy = new HandlerImpls.Spy();
        var implementations = new Dictionary<string, object>
        {
            ["Catalogue.IsPremium"] = new HandlerImpls.IsPremium(),
            ["Catalogue.ProductLabel"] = new HandlerImpls.ProductLabel(),
            ["Catalogue.PremiumNeedsWarranty"] = new HandlerImpls.PremiumNeedsWarranty(),
            ["Catalogue.HasDescription"] = new HandlerImpls.HasDescription(),
            ["Catalogue.ApplyPriceChange"] = new HandlerImpls.ApplyPriceChange(),
            ["Catalogue.Spy"] = spy,
            ["Catalogue.RefusesPrice"] = new HandlerImpls.RefusesPrice(),
            ["Catalogue.SetsStatus"] = new HandlerImpls.SetsStatus(),
            ["Catalogue.SetsNegativePrice"] = new HandlerImpls.SetsNegativePrice(),
            ["Catalogue.SetsMissingBrand"] = new HandlerImpls.SetsMissingBrand(),
            ["Catalogue.ApplyStockMovement"] = new HandlerImpls.ApplyStockMovement(),
            ["Catalogue.FillWarranty"] = new HandlerImpls.FillWarranty(),
            ["Catalogue.NameInCaps"] = new HandlerImpls.NameInCaps(),
            ["Catalogue.GuardDelete"] = new HandlerImpls.GuardDelete(),
        };
        return new CountingInvoker(new InProcessInvoker(
            Model.Contracts.Select(c => new BoundContract(SchemaMap.Contract(c, Model), implementations[c.QualifiedName]))));
    }

    public static CountingInvoker Invoker() => Invoker(out _);

    public static RecordService Records(Db db, IExtensionInvoker? invoker) => new(db.Provider, Model, invoker);

    public static CommandService Commands(Db db, IExtensionInvoker? invoker) => new(db.Provider, Model, new Clock(), invoker);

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

    /// <summary>A row inserted with IWriteBuilder.Insert only (no service, no calculation, rule or handler).</summary>
    public static long Insert(Db db, EntityDef entity, params (string Field, object? Value)[] values)
    {
        var stored = values.ToDictionary(v => v.Field, v => db.Provider.Values.ToDb(entity.Field(v.Field)!, v.Value));
        var insert = db.Provider.Writes.Insert(entity, stored);
        using var c = db.Open();
        return Convert.ToInt64(c.ExecuteScalar(insert.Sql, new DynamicParameters(insert.Parameters)), CultureInfo.InvariantCulture);
    }

    /// <summary>An Active product (inserted without the services; premium as stored).</summary>
    public static long ActiveProduct(Db db, string sku, decimal price, int warranty, string name = "OLED") =>
        Insert(db, Product, ("sku", sku), ("name", name), ("price", price), ("warrantyMonths", warranty), ("status", "Active"),
            ("premium", price >= 1000m));

    public static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    /// <summary>A record as the data API writes it (RecordJson), serialised.</summary>
    public static string ApiJson(EntityDef entity, Karu.Data.Records.Record record) => JsonSerializer.Serialize(RecordJson.ToJson(entity, record));
}

internal static class HandlerScenarios
{
    private static readonly Caller Manager = Caller.Unrestricted;

    private static CommandResult Run(HandlerShop.Db db, IExtensionInvoker? invoker, CommandDef command, long id, string input = "{}") =>
        HandlerShop.Commands(db, invoker).Run(command, id, HandlerShop.Json(input), Manager);

    private static IEnumerable<string> Contracts(CountingInvoker invoker) => invoker.Calls.Select(c => c.Contract);

    /// <summary>command-handlers "Rules guard the handler": a failing command rule answers its error and the handler is
    /// not called.</summary>
    public static void Rules_guard_the_handler(HandlerShop.Db db)
    {
        var id = HandlerShop.ActiveProduct(db, "TV-32", 100.00m, 24, name: "TV");
        var invoker = HandlerShop.Invoker();

        var r = Run(db, invoker, HandlerShop.GuardedReprice, id, """{"percent": 10}""");

        Assert.Equal(CommandStatus.Invalid, r.Status);
        Assert.Equal([new FieldError("name", "rule", "Name must be at least 3 characters long.")], r.Errors);
        Assert.DoesNotContain("Catalogue.ApplyPriceChange", Contracts(invoker));
        Assert.Equal(100.00m, HandlerShop.Column(db, HandlerShop.Product, id, "price"));
    }

    /// <summary>command-handlers "Handler sees sets and input": the record holds the new decidedAt (and every field, the
    /// computed ones included), the input record holds percent 10.</summary>
    public static void Handler_sees_sets_and_input(HandlerShop.Db db)
    {
        var id = HandlerShop.ActiveProduct(db, "TV-55", 100.00m, 24);
        var invoker = HandlerShop.Invoker(out var spy);

        var r = Run(db, invoker, HandlerShop.DecideProduct, id, """{"percent": 10}""");

        Assert.Equal(CommandStatus.Ok, r.Status);
        var (record, input) = Assert.Single(spy.Seen);
        Assert.Equal(HandlerShop.Now, record.Get<DateTime>("decidedAt"));
        Assert.Equal(id, record.Id);
        Assert.False(record.ForCalculation);
        Assert.Equal("TV-55 OLED", record.Get<string>("label"));
        Assert.False(record.Get<bool>("premium"));
        Assert.Equal("Catalogue.DecideProduct", input.Entity);
        Assert.Equal(10m, input.Get<decimal>("percent"));
        Assert.Equal(HandlerShop.Now, HandlerShop.Column(db, HandlerShop.Product, id, "decidedAt"));
        // The rules ran before the handler (D7 step 3, then 4).
        Assert.Equal(["Catalogue.IsPremium", "Catalogue.PremiumNeedsWarranty", "Catalogue.Spy"],
            Contracts(invoker).Where(c => c != "Catalogue.ProductLabel").Take(3));
    }

    /// <summary>command-handlers "Reprice an active product": 100.00 by 10 percent is 110.00 in the response and on a
    /// following read.</summary>
    public static void Reprice_an_active_product(HandlerShop.Db db)
    {
        var id = HandlerShop.ActiveProduct(db, "TV-55", 100.00m, 24);
        var invoker = HandlerShop.Invoker();

        var r = Run(db, invoker, HandlerShop.RepriceProduct, id, """{"percent": 10}""");

        Assert.Equal(CommandStatus.Ok, r.Status);
        Assert.Equal("110.00", RecordJson.Format(HandlerShop.Product.Field("price")!, r.Record!["price"]));
        var read = HandlerShop.Records(db, invoker).Get(HandlerShop.Product, id)!;
        Assert.Equal(110.00m, read["price"]);
        Assert.Equal(110.00m, HandlerShop.Column(db, HandlerShop.Product, id, "price"));

        // RepriceProduct is available for Active products only: the handler never runs on a Draft one.
        var draft = HandlerShop.Insert(db, HandlerShop.Product, ("sku", "TV-56"), ("name", "OLED"), ("price", 100.00m), ("status", "Draft"));
        var calls = invoker.Calls.Count;
        var notAvailable = Run(db, invoker, HandlerShop.RepriceProduct, draft, """{"percent": 10}""");
        Assert.Equal(CommandStatus.NotAvailable, notAvailable.Status);
        Assert.Equal(calls, invoker.Calls.Count);
    }

    /// <summary>command-handlers "Changed record breaks an entity rule": 950.00 by 10 percent is premium, warrantyMonths 6
    /// breaks PremiumNeedsWarranty on the changed record; the price stays 950.00.</summary>
    public static void Changed_record_breaks_an_entity_rule(HandlerShop.Db db)
    {
        var id = HandlerShop.ActiveProduct(db, "TV-55", 950.00m, 6);
        var invoker = HandlerShop.Invoker();

        var r = Run(db, invoker, HandlerShop.RepriceProduct, id, """{"percent": 10}""");

        Assert.Equal(CommandStatus.Invalid, r.Status);
        Assert.Equal([new FieldError("warrantyMonths", "rule", "Premium products need at least 12 warranty months.")], r.Errors);
        Assert.Equal(950.00m, HandlerShop.Column(db, HandlerShop.Product, id, "price"));
        Assert.Equal(false, HandlerShop.Column(db, HandlerShop.Product, id, "premium"));
        // Rules, the handler, the recalculation from the changed price, then the entity's rules again.
        var calls = Contracts(invoker).Where(c => c != "Catalogue.ProductLabel").ToList();
        Assert.Equal(["Catalogue.IsPremium", "Catalogue.PremiumNeedsWarranty", "Catalogue.ApplyPriceChange", "Catalogue.IsPremium",
            "Catalogue.PremiumNeedsWarranty"], calls);
    }

    /// <summary>command-handlers "Handler refuses": 422 with code handler on price, nothing written.</summary>
    public static void Handler_refuses(HandlerShop.Db db)
    {
        var id = HandlerShop.ActiveProduct(db, "TV-55", 100.00m, 24);

        var r = Run(db, HandlerShop.Invoker(), HandlerShop.RefuseReprice, id);

        Assert.Equal(CommandStatus.Invalid, r.Status);
        Assert.Null(r.Record);
        Assert.Equal([new FieldError("price", "handler", "Price changes need a reason.")], r.Errors);
        Assert.Equal(100.00m, HandlerShop.Column(db, HandlerShop.Product, id, "price"));
    }

    /// <summary>commands "Receive stock": a handler-only command; onHand 10 plus 5 is 15.</summary>
    public static void Receive_stock(HandlerShop.Db db)
    {
        var id = HandlerShop.Insert(db, HandlerShop.StockItem, ("name", "Cable"), ("onHand", 10));
        var commands = HandlerShop.Commands(db, HandlerShop.Invoker());

        var r = commands.Run(HandlerShop.ReceiveStock, id, HandlerShop.Json("""{"quantity": 5}"""), Manager);

        Assert.Equal(CommandStatus.Ok, r.Status);
        Assert.Equal(15, r.Record!["onHand"]);
        Assert.Equal(15, HandlerShop.Column(db, HandlerShop.StockItem, id, "onHand"));

        // Its input is validated before the handler runs.
        var bad = commands.Run(HandlerShop.ReceiveStock, id, HandlerShop.Json("""{"quantity": 0}"""), Manager);
        Assert.Equal(CommandStatus.Invalid, bad.Status);
        Assert.Equal("quantity", Assert.Single(bad.Errors).Field);
        Assert.Equal(15, HandlerShop.Column(db, HandlerShop.StockItem, id, "onHand"));
    }

    public static void Handler_without_an_invoker_throws(HandlerShop.Db db)
    {
        var id = HandlerShop.Insert(db, HandlerShop.StockItem, ("name", "Cable"), ("onHand", 10));

        var e = Assert.Throws<InvalidOperationException>(() => Run(db, null, HandlerShop.ReceiveStock, id, """{"quantity": 5}"""));

        Assert.Contains("Catalogue.StockItem has the command handler Catalogue.ApplyStockMovement", e.Message);
        Assert.Equal(10, HandlerShop.Column(db, HandlerShop.StockItem, id, "onHand"));
    }

    /// <summary>command-handlers "Handler sets the state field": an extension failure naming the handler, nothing written.</summary>
    public static void Handler_sets_the_state_field(HandlerShop.Db db)
    {
        var id = HandlerShop.Insert(db, HandlerShop.Product, ("sku", "TV-55"), ("name", "OLED"), ("price", 100.00m), ("status", "Draft"));

        var e = Assert.Throws<ExtensionFailedException>(() => Run(db, HandlerShop.Invoker(), HandlerShop.ActivateByHandler, id));

        Assert.Equal("Catalogue.SetsStatus", e.Contract);
        Assert.Equal("Contract 'Catalogue.SetsStatus' failed: the handler changed 'status', a state field; state fields change only through transition.",
            e.Failure);
        Assert.Equal("Draft", HandlerShop.Column(db, HandlerShop.Product, id, "status"));
    }

    /// <summary>command-handlers "Change breaks a field rule": the failure (the log text) names price and the broken rule.</summary>
    public static void Change_breaks_a_field_rule(HandlerShop.Db db)
    {
        var id = HandlerShop.ActiveProduct(db, "TV-55", 100.00m, 24);

        var e = Assert.Throws<ExtensionFailedException>(() => Run(db, HandlerShop.Invoker(), HandlerShop.BreakPrice, id));

        Assert.Equal("Catalogue.SetsNegativePrice", e.Contract);
        Assert.Equal("Contract 'Catalogue.SetsNegativePrice' failed: the handler set 'price' to -1: Price must be at least 0.", e.Failure);
        Assert.Equal("Catalogue.SetsNegativePrice failed.", e.PublicMessage);
        Assert.Equal(100.00m, HandlerShop.Column(db, HandlerShop.Product, id, "price"));
    }

    public static void Change_to_a_missing_reference(HandlerShop.Db db)
    {
        var id = HandlerShop.ActiveProduct(db, "TV-55", 100.00m, 24);

        var e = Assert.Throws<ExtensionFailedException>(() => Run(db, HandlerShop.Invoker(), HandlerShop.PointAtMissingBrand, id));

        Assert.Equal("Catalogue.SetsMissingBrand", e.Contract);
        Assert.Equal("Contract 'Catalogue.SetsMissingBrand' failed: the handler set 'brand' to 99: Brand 99 does not exist.", e.Failure);
        Assert.Null(HandlerShop.Column(db, HandlerShop.Product, id, "brand"));
    }

    /// <summary>D7 step 4c: the stored calculation premium is recalculated from the changed price and written with it.</summary>
    public static void Stored_calculations_follow_the_changed_price(HandlerShop.Db db)
    {
        var id = HandlerShop.ActiveProduct(db, "TV-55", 500.00m, 24);
        Assert.Equal(false, HandlerShop.Column(db, HandlerShop.Product, id, "premium"));

        var r = Run(db, HandlerShop.Invoker(), HandlerShop.RepriceProduct, id, """{"percent": 100}""");

        Assert.Equal(CommandStatus.Ok, r.Status);
        Assert.Equal(1000.00m, r.Record!["price"]);
        Assert.Equal(true, r.Record["premium"]);
        Assert.Equal(1000.00m, HandlerShop.Column(db, HandlerShop.Product, id, "price"));
        Assert.Equal(true, HandlerShop.Column(db, HandlerShop.Product, id, "premium"));
    }

    /// <summary>command-handlers "Create handler fills a field": warrantyMonths 0 in the body becomes 24.</summary>
    public static void Create_handler_fills_a_field(HandlerShop.Db db)
    {
        var invoker = HandlerShop.Invoker();
        var records = HandlerShop.Records(db, invoker);

        var r = records.Create(HandlerShop.Product, HandlerShop.Json("""{"sku": "TV-55", "name": "OLED", "price": "99.00", "warrantyMonths": 0}"""));

        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        Assert.Equal(24, r.Record!["warrantyMonths"]);
        var id = (long)r.Record["id"]!;
        Assert.Equal(24, HandlerShop.Column(db, HandlerShop.Product, id, "warrantyMonths"));
        // The create handler gets the empty input of the explicit create command.
        var call = invoker.Calls.Single(c => c.Contract == "Catalogue.FillWarranty");
        using var json = JsonDocument.Parse(call.Input);
        Assert.Equal("Catalogue.CreateProduct", json.RootElement.GetProperty("command").GetString());
        Assert.Equal("{}", json.RootElement.GetProperty("input").GetRawText());

        var kept = records.Create(HandlerShop.Product, HandlerShop.Json("""{"sku": "TV-56", "name": "OLED", "price": "99.00", "warrantyMonths": 6}"""));
        Assert.Equal(6, kept.Record!["warrantyMonths"]);
    }

    /// <summary>The explicit update command's handler runs on every update: the name is stored in capitals.</summary>
    public static void Update_handler_changes_the_record(HandlerShop.Db db)
    {
        var id = HandlerShop.ActiveProduct(db, "TV-55", 100.00m, 24);

        var r = HandlerShop.Records(db, HandlerShop.Invoker()).Update(HandlerShop.Product, id,
            HandlerShop.Json("""{"sku": "TV-55", "name": "oled tv", "price": "100.00", "warrantyMonths": 24}"""));

        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        Assert.Equal("OLED TV", r.Record!["name"]);
        Assert.Equal("OLED TV", HandlerShop.Column(db, HandlerShop.Product, id, "name"));
        Assert.Equal("Active", HandlerShop.Column(db, HandlerShop.Product, id, "status"));
    }

    /// <summary>command-handlers "Delete handler refuses": DeleteStatus.Invalid with one handler error on no field, and
    /// the product is still live.</summary>
    public static void Delete_handler_refuses(HandlerShop.Db db)
    {
        var id = HandlerShop.ActiveProduct(db, "KEEP-1", 100.00m, 24);
        var records = HandlerShop.Records(db, HandlerShop.Invoker());

        var r = records.Delete(HandlerShop.Product, id);

        Assert.Equal(DeleteStatus.Invalid, r.Status);
        Assert.Equal([new FieldError(null, "handler", "Kept products cannot be deleted.")], r.Errors);
        Assert.NotNull(records.Get(HandlerShop.Product, id));

        // A product the handler accepts is deleted.
        var other = HandlerShop.ActiveProduct(db, "TV-55", 100.00m, 24);
        Assert.Equal(DeleteStatus.Deleted, records.Delete(HandlerShop.Product, other).Status);
        Assert.Null(records.Get(HandlerShop.Product, other));
    }

    /// <summary>command-handlers "Handlers on standard commands": a change from a delete handler is an extension failure.</summary>
    public static void Delete_handler_change_is_an_extension_failure(HandlerShop.Db db)
    {
        var id = HandlerShop.ActiveProduct(db, "CHG-1", 100.00m, 24);
        var records = HandlerShop.Records(db, HandlerShop.Invoker());

        var e = Assert.Throws<ExtensionFailedException>(() => records.Delete(HandlerShop.Product, id));

        Assert.Equal("Catalogue.GuardDelete", e.Contract);
        Assert.Equal("Contract 'Catalogue.GuardDelete' failed: a delete handler cannot change the record; it changed 'name'.", e.Failure);
        Assert.Equal("OLED", records.Get(HandlerShop.Product, id)!["name"]);
    }

    /// <summary>The response of command-handlers "Reprice on PostgreSQL" (1299.99 by -12.5 percent is 1137.49), the same
    /// text on every provider.</summary>
    public const string RepricedResponse =
        """{"id":1,"sku":"TV-55","name":"OLED","price":"1137.49","warrantyMonths":24,"status":"Active","brand":null,"decidedAt":null,"label":"TV-55 OLED","premium":true}""";

    public static void Reprice_by_a_negative_percent(HandlerShop.Db db)
    {
        var id = HandlerShop.ActiveProduct(db, "TV-55", 1299.99m, 24);
        Assert.Equal(1L, id);

        var r = Run(db, HandlerShop.Invoker(), HandlerShop.RepriceProduct, id, """{"percent": -12.5}""");

        Assert.Equal(CommandStatus.Ok, r.Status);
        Assert.Equal(RepricedResponse, HandlerShop.ApiJson(HandlerShop.Product, r.Record!));
        Assert.Equal(1137.49m, HandlerShop.Column(db, HandlerShop.Product, id, "price"));

        // A refused handler leaves no change.
        var refused = Run(db, HandlerShop.Invoker(), HandlerShop.RefuseReprice, id);
        Assert.Equal([new FieldError("price", "handler", "Price changes need a reason.")], refused.Errors);
        Assert.Equal(1137.49m, HandlerShop.Column(db, HandlerShop.Product, id, "price"));
    }
}
