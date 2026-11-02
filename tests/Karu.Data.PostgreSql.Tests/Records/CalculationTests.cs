using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Dapper;
using Karu.Data.Commands;
using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Data.Records;
using Karu.Data.Schema;
using Karu.Extensions;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using MetaKind = Karu.Metamodel.ContractKind;

namespace Karu.Data.PostgreSql.Tests.Records;

/// <summary>
/// add-extension-sdk group 6 on PostgreSQL: the port of the SQLite CalculationTests, with the same code-built model,
/// data and expectations (CalcShop and CalcScenarios are copied from there; keep the copies in step). Each test runs in
/// a fresh schema.
/// </summary>
public class CalculationTests : IDisposable
{
    private readonly PgSchema _schema = new();

    /// <summary>xUnit does not construct the class for a skipped [PostgresFact], so the schema needs no guard.</summary>
    public CalculationTests() => CalcShop.CreateTables(_schema.Provider, _schema.Open);

    public void Dispose() => _schema.Dispose();

    private CalcShop.Db D => new(_schema.Provider, _schema.Open);

    [PostgresFact] public void Create_sets_the_stored_value() => CalcScenarios.Create_sets_the_stored_value(D);
    [PostgresFact] public void Update_recalculates() => CalcScenarios.Update_recalculates(D);
    [PostgresFact] public void Invalid_body_calls_no_calculation() => CalcScenarios.Invalid_body_calls_no_calculation(D);
    [PostgresFact] public void Model_without_computed_fields_never_calls_the_invoker() => CalcScenarios.Model_without_computed_fields_never_calls_the_invoker(D);
    [PostgresFact] public void Computed_fields_without_an_invoker_throw() => CalcScenarios.Computed_fields_without_an_invoker_throw(D);
    [PostgresFact] public void Command_recalculates() => CalcScenarios.Command_recalculates(D);
    [PostgresFact] public void Read_calculates_the_value() => CalcScenarios.Read_calculates_the_value(D);
    [PostgresFact] public void Query_filters_on_a_stored_field() => CalcScenarios.Query_filters_on_a_stored_field(D);
    [PostgresFact] public void Referenced_record_changes() => CalcScenarios.Referenced_record_changes(D);
    [PostgresFact] public void Existing_rows_after_the_migration() => CalcScenarios.Existing_rows_after_the_migration(D);
    [PostgresFact] public void Calculation_throws() => CalcScenarios.Calculation_throws(D);
    [PostgresFact] public void Too_many_decimals() => CalcScenarios.Too_many_decimals(D);
    [PostgresFact] public void Record_for_rules_holds_every_field() => CalcScenarios.Record_for_rules_holds_every_field(D);

    /// <summary>A real concurrent change: a second connection (its own pool) commits the state change after the
    /// calculation and before the guarded write; the guard misses and the command writes nothing.</summary>
    [PostgresFact]
    public void Guarded_update_writes_the_computed_column_and_a_concurrent_change_writes_nothing()
    {
        var other = _schema.NewProvider();
        CalcScenarios.Guarded_update(D,
            (id, entity) => (_, _) =>
            {
                using var c = other.Connections.Open();
                Assert.Equal(1, c.Execute($"UPDATE \"{entity.Table}\" SET \"status\" = 'Discontinued' WHERE \"id\" = {id}"));
            },
            expectedStateAfter: "Discontinued");
    }
}

/// <summary>Calculations used by the tests, bound with <see cref="InProcessInvoker"/>.</summary>
internal static class Calcs
{
    public sealed class IsPremium : Calculation<bool?>
    {
        public override bool? Calculate(EntityRecord record) =>
            record.Get<decimal?>("price") is { } price ? price >= 1000m : null;
    }

    public sealed class StatusSeen : Calculation<string>
    {
        public override string Calculate(EntityRecord record) => record.Get<string>("status");
    }

    public sealed class BrandName : Calculation<string?>
    {
        public override string? Calculate(EntityRecord record) => record.Ref("brand")?.Display;
    }

    public sealed class ProductLabel : Calculation<string>
    {
        public override string Calculate(EntityRecord record) => $"{record.Get<string>("sku")} {record.Get<string>("name")}";
    }

    public sealed class Boom : Calculation<bool>
    {
        public override bool Calculate(EntityRecord record) => throw new InvalidOperationException("boom");
    }

    public sealed class GadgetFee : Calculation<decimal>
    {
        public override decimal Calculate(EntityRecord record) => 1.005m;
    }
}

/// <summary>Counts the calls and keeps the inputs of an inner invoker.</summary>
internal sealed class CountingInvoker(IExtensionInvoker inner) : IExtensionInvoker
{
    public List<(string Contract, string Input)> Calls { get; } = [];

    public Task<InvocationResult> InvokeAsync(string contract, JsonElement input, CancellationToken ct = default)
    {
        Calls.Add((contract, input.GetRawText()));
        return inner.InvokeAsync(contract, input, ct);
    }
}

/// <summary>The calculation fixture: Brand, Product (stored premium, statusSeen and brandSeen, label not stored, a
/// lifecycle), Gadget (a 3-decimal fee into scale 2), Widget (a throwing calculation) and Note (no computed fields).</summary>
internal static class CalcShop
{
    internal sealed record Db(IDialectProvider Provider, Func<DbConnection> Open);

    private static FieldDef F(string entity, string name, FieldType type, bool required = false, bool unique = false,
        IReadOnlyList<string>? values = null, bool readOnly = false, string? defaultValue = null) =>
        new(name, type, Naming.Column(name), Label.ForField("catalogue", entity, name), required: required, unique: unique,
            enumValues: values, readOnly: readOnly, defaultValue: defaultValue, precision: 12, scale: 2);

    private static FieldDef C(string entity, string name, FieldType type, string contract, bool stored) =>
        new(name, type, Naming.Column(name), Label.ForField("catalogue", entity, name), readOnly: true,
            precision: 12, scale: 2, computed: "Catalogue." + contract, stored: stored);

    public static EntityDef Brand { get; } = new("catalogue", "Brand", [F("Brand", "name", FieldType.String, required: true, unique: true)]);

    public static EntityDef Product { get; } = new("catalogue", "Product",
    [
        F("Product", "sku", FieldType.String, required: true, unique: true),
        F("Product", "name", FieldType.String, required: true),
        new("brand", FieldType.Ref, Naming.ReferenceColumn("brand"), Label.ForField("catalogue", "Product", "brand"),
            target: new ReferenceTarget("Catalogue.Brand", Naming.Table("catalogue", "Brand"))),
        F("Product", "price", FieldType.Decimal),
        F("Product", "status", FieldType.Enum, required: true, values: ["Draft", "Active", "Discontinued"], readOnly: true, defaultValue: "Draft"),
        C("Product", "label", FieldType.String, "ProductLabel", stored: false),
        C("Product", "premium", FieldType.Bool, "IsPremium", stored: true),
        C("Product", "statusSeen", FieldType.String, "StatusSeen", stored: true),
        C("Product", "brandSeen", FieldType.String, "BrandName", stored: true),
    ])
    {
        StateMachines = [new StateMachineDef("status", [new StateMoves("Draft", ["Active"]), new StateMoves("Active", ["Discontinued"])])],
    };

    public static EntityDef Gadget { get; } = new("catalogue", "Gadget",
        [F("Gadget", "name", FieldType.String, required: true), C("Gadget", "fee", FieldType.Decimal, "GadgetFee", stored: true)]);

    public static EntityDef Widget { get; } = new("catalogue", "Widget",
        [F("Widget", "name", FieldType.String, required: true), C("Widget", "boom", FieldType.Bool, "Boom", stored: true)]);

    public static EntityDef Note { get; } = new("catalogue", "Note", [F("Note", "title", FieldType.String, required: true)]);

    public static IReadOnlyList<EntityDef> Entities { get; } = [Brand, Product, Gadget, Widget, Note];

    public static readonly CommandDef PublishProduct = new("PublishProduct", "catalogue", "Catalogue.Product", CommandKind.Custom,
        new TransitionDef("status", ["Draft"], "Active"), null, [], [], []);

    public static readonly QueryDef PremiumProducts = new("PremiumProducts", "catalogue", "Catalogue.Product",
        ["sku", "price", "premium"], new CondCompare("premium", CondOp.Eq, true), [new OrderDef("sku")]);

    private static ContractDef Calc(string name, string input, FieldType output) =>
        new(name, "catalogue", MetaKind.Calculation, "Catalogue." + input, output, []);

    public static AppModel Model { get; } = new("backoffice", "Back office",
        [new FeatureDef("catalogue", "Catalogue", Entities, [PremiumProducts])
        {
            Commands = [PublishProduct],
            Contracts =
            [
                Calc("IsPremium", "Product", FieldType.Bool),
                Calc("StatusSeen", "Product", FieldType.String),
                Calc("BrandName", "Product", FieldType.String),
                Calc("ProductLabel", "Product", FieldType.String),
                Calc("GadgetFee", "Gadget", FieldType.Decimal),
                Calc("Boom", "Widget", FieldType.Bool),
            ],
        }],
        new DataSourceDef("default", "postgresql", null));

    /// <summary>Every contract of <see cref="Model"/> bound to its in-test implementation, behind a counter.</summary>
    public static CountingInvoker Invoker()
    {
        var implementations = new Dictionary<string, object>
        {
            ["Catalogue.IsPremium"] = new Calcs.IsPremium(),
            ["Catalogue.StatusSeen"] = new Calcs.StatusSeen(),
            ["Catalogue.BrandName"] = new Calcs.BrandName(),
            ["Catalogue.ProductLabel"] = new Calcs.ProductLabel(),
            ["Catalogue.GadgetFee"] = new Calcs.GadgetFee(),
            ["Catalogue.Boom"] = new Calcs.Boom(),
        };
        return new CountingInvoker(new InProcessInvoker(
            Model.Contracts.Select(c => new BoundContract(SchemaMap.Contract(c, Model), implementations[c.QualifiedName]))));
    }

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

    public static long Count(Db db, EntityDef entity)
    {
        using var c = db.Open();
        return Convert.ToInt64(c.ExecuteScalar($"SELECT COUNT(*) FROM \"{entity.Table}\""), CultureInfo.InvariantCulture);
    }

    /// <summary>A row inserted with IWriteBuilder.Insert only (no service, no calculation).</summary>
    public static long Insert(Db db, EntityDef entity, params (string Field, object? Value)[] values)
    {
        var stored = values.ToDictionary(v => v.Field, v => db.Provider.Values.ToDb(entity.Field(v.Field)!, v.Value));
        var insert = db.Provider.Writes.Insert(entity, stored);
        using var c = db.Open();
        return Convert.ToInt64(c.ExecuteScalar(insert.Sql, new DynamicParameters(insert.Parameters)), CultureInfo.InvariantCulture);
    }

    public static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();
}

internal static class CalcScenarios
{
    private static RecordService Records(CalcShop.Db db, IExtensionInvoker? invoker) => new(db.Provider, CalcShop.Model, invoker);

    private static long NewProduct(RecordService records, string sku, string price, long? brand = null)
    {
        var brandJson = brand is { } b ? $", \"brand\": {b}" : "";
        var r = records.Create(CalcShop.Product, CalcShop.Json($"{{\"sku\": \"{sku}\", \"name\": \"OLED\", \"price\": \"{price}\"{brandJson}}}"));
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        return (long)r.Record!["id"]!;
    }

    public static void Create_sets_the_stored_value(CalcShop.Db db)
    {
        var invoker = CalcShop.Invoker();
        var r = Records(db, invoker).Create(CalcShop.Product, CalcShop.Json("""{"sku": "TV-55", "name": "OLED", "price": "1299.00"}"""));

        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        Assert.Equal(true, r.Record!["premium"]);
        Assert.Equal("Draft", r.Record["statusSeen"]);
        var id = (long)r.Record["id"]!;
        Assert.Equal(true, CalcShop.Column(db, CalcShop.Product, id, "premium"));
        Assert.Equal("Draft", CalcShop.Column(db, CalcShop.Product, id, "statusSeen"));

        // The calculation input is the proposed record with id null and no computed fields (D5, D8 step 2).
        var input = invoker.Calls.First(c => c.Contract == "Catalogue.IsPremium").Input;
        using var doc = JsonDocument.Parse(input);
        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("id").ValueKind);
        Assert.Equal(1299.00m, doc.RootElement.GetProperty("price").GetDecimal());
        Assert.False(doc.RootElement.TryGetProperty("premium", out _));
        Assert.False(doc.RootElement.TryGetProperty("label", out _));
    }

    public static void Update_recalculates(CalcShop.Db db)
    {
        var records = Records(db, CalcShop.Invoker());
        var id = NewProduct(records, "TV-55", "1299.00");
        Assert.Equal(true, CalcShop.Column(db, CalcShop.Product, id, "premium"));

        var invoker = CalcShop.Invoker();
        var r = Records(db, invoker).Update(CalcShop.Product, id, CalcShop.Json("""{"sku": "TV-55", "name": "OLED", "price": "499.00"}"""));

        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        Assert.Equal(false, r.Record!["premium"]);
        Assert.Equal(false, CalcShop.Column(db, CalcShop.Product, id, "premium"));
        // The update's proposed record carries the id and the stored state.
        using var doc = JsonDocument.Parse(invoker.Calls.First(c => c.Contract == "Catalogue.IsPremium").Input);
        Assert.Equal(id, doc.RootElement.GetProperty("id").GetInt64());
        Assert.Equal("Draft", doc.RootElement.GetProperty("status").GetString());
    }

    public static void Invalid_body_calls_no_calculation(CalcShop.Db db)
    {
        var invoker = CalcShop.Invoker();
        var records = Records(db, invoker);

        var r = records.Create(CalcShop.Product, CalcShop.Json("""{"sku": "TV-55", "price": "1299.00"}"""));
        Assert.Equal(new FieldError("name", "required", "Name is required."), Assert.Single(r.Errors));
        Assert.Empty(invoker.Calls);

        var set = records.Create(CalcShop.Product, CalcShop.Json("""{"sku": "TV-55", "name": "OLED", "premium": true}"""));
        Assert.Equal(new FieldError("premium", "readOnly", "Premium is calculated and cannot be set."), Assert.Single(set.Errors));
        Assert.Empty(invoker.Calls);

        var id = CalcShop.Insert(db, CalcShop.Product, ("sku", "TV-56"), ("name", "OLED"), ("status", "Draft"));
        var u = records.Update(CalcShop.Product, id, CalcShop.Json("""{"sku": "TV-56", "price": "1.00"}"""));
        Assert.Equal(new FieldError("name", "required", "Name is required."), Assert.Single(u.Errors));
        Assert.Empty(invoker.Calls);
        Assert.Equal(1L, CalcShop.Count(db, CalcShop.Product));
    }

    public static void Model_without_computed_fields_never_calls_the_invoker(CalcShop.Db db)
    {
        var invoker = CalcShop.Invoker();
        var records = Records(db, invoker);

        var c = records.Create(CalcShop.Note, CalcShop.Json("""{"title": "hello"}"""));
        Assert.True(c.IsValid);
        var id = (long)c.Record!["id"]!;
        Assert.True(records.Update(CalcShop.Note, id, CalcShop.Json("""{"title": "again"}""")).IsValid);
        Assert.Equal("again", records.Get(CalcShop.Note, id)!["title"]);
        Assert.Single(records.List(CalcShop.Note, new ListRequest()).Items);
        Assert.Equal(DeleteStatus.Deleted, records.Delete(CalcShop.Note, id).Status);
        Assert.Empty(invoker.Calls);

        // Without an invoker, an entity without computed fields works as before.
        var plain = Records(db, null);
        Assert.True(plain.Create(CalcShop.Note, CalcShop.Json("""{"title": "plain"}""")).IsValid);
        Assert.Single(plain.List(CalcShop.Note, new ListRequest()).Items);
    }

    public static void Computed_fields_without_an_invoker_throw(CalcShop.Db db)
    {
        var records = Records(db, null);
        var body = CalcShop.Json("""{"sku": "TV-55", "name": "OLED", "price": "1299.00"}""");
        var id = CalcShop.Insert(db, CalcShop.Product, ("sku", "TV-56"), ("name", "OLED"), ("status", "Draft"));

        var create = Assert.Throws<InvalidOperationException>(() => records.Create(CalcShop.Product, body));
        Assert.Contains("Catalogue.Product has computed fields", create.Message);
        Assert.Throws<InvalidOperationException>(() => records.Update(CalcShop.Product, id, body));
        Assert.Throws<InvalidOperationException>(() => records.Get(CalcShop.Product, id));
        Assert.Throws<InvalidOperationException>(() => records.List(CalcShop.Product, new ListRequest()));
        Assert.Throws<InvalidOperationException>(() =>
            new CommandService(db.Provider, CalcShop.Model).Run(CalcShop.PublishProduct, id, default, Caller.Unrestricted));
        Assert.Equal(1L, CalcShop.Count(db, CalcShop.Product));
        Assert.Equal("Draft", CalcShop.Column(db, CalcShop.Product, id, "status"));
    }

    public static void Command_recalculates(CalcShop.Db db)
    {
        var id = NewProduct(Records(db, CalcShop.Invoker()), "TV-55", "1299.00");
        Assert.Equal("Draft", CalcShop.Column(db, CalcShop.Product, id, "statusSeen"));

        var invoker = CalcShop.Invoker();
        var r = new CommandService(db.Provider, CalcShop.Model, extensions: invoker).Run(CalcShop.PublishProduct, id, default, Caller.Unrestricted);

        Assert.Equal(CommandStatus.Ok, r.Status);
        Assert.Equal("Active", r.Record!["status"]);
        Assert.Equal("Active", r.Record["statusSeen"]);
        Assert.Equal("TV-55 OLED", r.Record["label"]);
        Assert.Equal("Active", CalcShop.Column(db, CalcShop.Product, id, "statusSeen"));
        Assert.Equal(true, CalcShop.Column(db, CalcShop.Product, id, "premium"));
        using var doc = JsonDocument.Parse(invoker.Calls.First(c => c.Contract == "Catalogue.StatusSeen").Input);
        Assert.Equal("Active", doc.RootElement.GetProperty("status").GetString());
        Assert.Equal(id, doc.RootElement.GetProperty("id").GetInt64());
    }

    public static void Guarded_update(CalcShop.Db db, Func<long, EntityDef, Action<DbConnection, DbTransaction>> concurrentChange,
        string expectedStateAfter)
    {
        var id = NewProduct(Records(db, CalcShop.Invoker()), "TV-55", "1299.00");
        var invoker = CalcShop.Invoker();
        var service = new CommandService(db.Provider, CalcShop.Model, extensions: invoker) { BeforeWrite = concurrentChange(id, CalcShop.Product) };

        var r = service.Run(CalcShop.PublishProduct, id, default, Caller.Unrestricted);

        Assert.Equal(CommandStatus.NotAvailable, r.Status);
        Assert.Null(r.Record);
        Assert.Contains(invoker.Calls, c => c.Contract == "Catalogue.StatusSeen");
        Assert.Equal(expectedStateAfter, CalcShop.Column(db, CalcShop.Product, id, "status"));
        Assert.Equal("Draft", CalcShop.Column(db, CalcShop.Product, id, "statusSeen"));
    }

    public static void Read_calculates_the_value(CalcShop.Db db)
    {
        var records = Records(db, CalcShop.Invoker());
        var created = records.Create(CalcShop.Product, CalcShop.Json("""{"sku": "TV-55", "name": "OLED", "price": "99.00"}"""));
        Assert.Equal("TV-55 OLED", created.Record!["label"]);
        var id = (long)created.Record["id"]!;

        Assert.Equal("TV-55 OLED", records.Get(CalcShop.Product, id)!["label"]);
        var updated = records.Update(CalcShop.Product, id, CalcShop.Json("""{"sku": "TV-55", "name": "QLED", "price": "99.00"}"""));
        Assert.Equal("TV-55 QLED", updated.Record!["label"]);

        NewProduct(records, "TV-65", "1500.00");
        var list = records.List(CalcShop.Product, new ListRequest(Sort: "sku"));
        Assert.Equal(new string?[] { "TV-55 QLED", "TV-65 OLED" }, list.Items.Select(i => (string?)i["label"]).ToArray());

        // The read calculation sees the stored record: its id and stored values, never the computed fields.
        var invoker = CalcShop.Invoker();
        Records(db, invoker).Get(CalcShop.Product, id);
        var call = Assert.Single(invoker.Calls);
        Assert.Equal("Catalogue.ProductLabel", call.Contract);
        using var doc = JsonDocument.Parse(call.Input);
        Assert.Equal(id, doc.RootElement.GetProperty("id").GetInt64());
        Assert.False(doc.RootElement.TryGetProperty("premium", out _));
        Assert.False(doc.RootElement.TryGetProperty("deletedAt", out _));
    }

    public static void Query_filters_on_a_stored_field(CalcShop.Db db)
    {
        var records = Records(db, CalcShop.Invoker());
        NewProduct(records, "TV-55", "1299.00");
        NewProduct(records, "TV-32", "99.00");

        var r = records.Query(CalcShop.PremiumProducts, new ListRequest());

        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        var row = Assert.Single(r.Items);
        Assert.Equal("TV-55", row["sku"]);
        Assert.Equal(1299.00m, row["price"]);
        Assert.Equal(true, row["premium"]);
    }

    public static void Referenced_record_changes(CalcShop.Db db)
    {
        var records = Records(db, CalcShop.Invoker());
        var brand = (long)records.Create(CalcShop.Brand, CalcShop.Json("""{"name": "Lumina"}""")).Record!["id"]!;
        var id = NewProduct(records, "TV-55", "1299.00", brand);
        Assert.Equal("Lumina", CalcShop.Column(db, CalcShop.Product, id, "brandSeen"));

        Assert.True(records.Update(CalcShop.Brand, brand, CalcShop.Json("""{"name": "Lumix"}""")).IsValid);

        var read = records.Get(CalcShop.Product, id)!;
        Assert.Equal("Lumina", read["brandSeen"]);
        Assert.Equal(new RefValue(brand, "Lumix"), read["brand"]);
        Assert.Equal("Lumina", CalcShop.Column(db, CalcShop.Product, id, "brandSeen"));

        // Saved again, the product picks up the new display text.
        var saved = records.Update(CalcShop.Product, id, CalcShop.Json($$"""{"sku": "TV-55", "name": "OLED", "price": "1299.00", "brand": {{brand}}}"""));
        Assert.Equal("Lumix", saved.Record!["brandSeen"]);
    }

    public static void Existing_rows_after_the_migration(CalcShop.Db db)
    {
        var id = CalcShop.Insert(db, CalcShop.Product, ("sku", "TV-55"), ("name", "OLED"), ("price", 1299.00m), ("status", "Draft"));
        var records = Records(db, CalcShop.Invoker());

        var read = records.Get(CalcShop.Product, id)!;
        Assert.Null(read["premium"]);
        Assert.Null(CalcShop.Column(db, CalcShop.Product, id, "premium"));
        Assert.Equal("TV-55 OLED", read["label"]);

        var updated = records.Update(CalcShop.Product, id, CalcShop.Json("""{"sku": "TV-55", "name": "OLED", "price": "1299.00"}"""));
        Assert.Equal(true, updated.Record!["premium"]);
        Assert.Equal(true, CalcShop.Column(db, CalcShop.Product, id, "premium"));
    }

    public static void Calculation_throws(CalcShop.Db db)
    {
        var records = Records(db, CalcShop.Invoker());

        var e = Assert.Throws<ExtensionFailedException>(() => records.Create(CalcShop.Widget, CalcShop.Json("""{"name": "w"}""")));
        Assert.Equal("Catalogue.Boom", e.Contract);
        Assert.Equal("Contract 'Catalogue.Boom' failed: boom", e.Failure);
        Assert.Equal(e.Failure, e.Message);
        Assert.Equal("Catalogue.Boom failed.", e.PublicMessage);
        Assert.Equal(0L, CalcShop.Count(db, CalcShop.Widget));

        var id = CalcShop.Insert(db, CalcShop.Widget, ("name", "old"));
        Assert.Throws<ExtensionFailedException>(() => records.Update(CalcShop.Widget, id, CalcShop.Json("""{"name": "new"}""")));
        using var c = db.Open();
        Assert.Equal("old", c.ExecuteScalar($"SELECT \"name\" FROM \"{CalcShop.Widget.Table}\" WHERE \"id\" = {id}"));
    }

    public static void Too_many_decimals(CalcShop.Db db)
    {
        var records = Records(db, CalcShop.Invoker());

        var e = Assert.Throws<ExtensionFailedException>(() => records.Create(CalcShop.Gadget, CalcShop.Json("""{"name": "g"}""")));
        Assert.Equal("Catalogue.GadgetFee", e.Contract);
        Assert.Equal("Contract 'Catalogue.GadgetFee' failed: the result 1.005 does not fit Catalogue.Gadget.fee: Fee allows at most 2 decimal places.",
            e.Failure);
        Assert.Equal(0L, CalcShop.Count(db, CalcShop.Gadget));
    }

    /// <summary>The record built for rules (group 8): every field readable, stored values from the stored calculation
    /// and the ones that are not stored calculated.</summary>
    public static void Record_for_rules_holds_every_field(CalcShop.Db db)
    {
        var records = Records(db, CalcShop.Invoker());
        var proposed = new Dictionary<string, object?>
        {
            ["id"] = null, ["sku"] = "TV-55", ["name"] = "OLED", ["brand"] = new RefValue(4, "Lumina"), ["price"] = 1299.00m,
            ["status"] = "Draft", ["premium"] = false,
        };
        var stored = records.Calculations.Stored(CalcShop.Product, proposed);
        var record = records.Calculations.ForRules(CalcShop.Product, proposed, stored);

        Assert.False(record.ForCalculation);
        Assert.Null(record.Id);
        Assert.True(record.Get<bool>("premium"));
        Assert.Equal("Draft", record.Get<string>("statusSeen"));
        Assert.Equal("Lumina", record.Get<string>("brandSeen"));
        Assert.Equal("TV-55 OLED", record.Get<string>("label"));
        Assert.Equal(new RecordRef(4, "Lumina"), record.Ref("brand"));
    }
}
