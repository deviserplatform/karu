using System.Text.Json;
using Karu.Data.Migrations;
using Karu.Data.Records;
using Karu.Data.PostgreSql.Tests.Migrations;
using Karu.Metamodel;

namespace Karu.Data.PostgreSql.Tests.Records;

/// <summary>
/// A code-built lifecycle model (design D6): catalogue Brand, Category (with parent) and Product with the status
/// lifecycle Draft → Active → Discontinued, <c>readonlyWhen: { status: Discontinued }</c> and PublishProduct /
/// DiscontinueProduct; orders Order with Draft → Submitted, SubmitOrder, and explicit <c>kind: update</c> and
/// <c>kind: delete</c> commands with <c>availableWhen: { status: Draft }</c>. State fields are read-only with a default,
/// as the builder makes them (EntityDef does not enforce it).
/// </summary>
internal static class LifecycleModel
{
    private static FieldDef F(string feature, string entity, string name, FieldType type, bool required = false, bool unique = false,
        IReadOnlyList<string>? values = null, bool readOnly = false, string? defaultValue = null) =>
        new(name, type, Naming.Column(name), Label.ForField(feature, entity, name), required: required, unique: unique,
            enumValues: values, precision: 12, scale: 2, readOnly: readOnly, defaultValue: defaultValue);

    private static FieldDef Ref(string entity, string name, string target, bool required = false) =>
        new(name, FieldType.Ref, Naming.ReferenceColumn(name), Label.ForField("catalogue", entity, name), required: required,
            target: new ReferenceTarget("Catalogue." + target, Naming.Table("catalogue", target)));

    public static AppModel Build()
    {
        var brand = new EntityDef("catalogue", "Brand", [F("catalogue", "Brand", "name", FieldType.String, required: true, unique: true)]);
        var category = new EntityDef("catalogue", "Category",
            [F("catalogue", "Category", "name", FieldType.String, required: true, unique: true), Ref("Category", "parent", "Category")]);
        var product = new EntityDef("catalogue", "Product",
        [
            F("catalogue", "Product", "sku", FieldType.String, required: true, unique: true),
            F("catalogue", "Product", "name", FieldType.String, required: true),
            Ref("Product", "brand", "Brand", required: true),
            Ref("Product", "category", "Category"),
            F("catalogue", "Product", "price", FieldType.Decimal),
            F("catalogue", "Product", "status", FieldType.Enum, values: ["Draft", "Active", "Discontinued"], readOnly: true, defaultValue: "Draft"),
        ])
        {
            StateMachines = [new StateMachineDef("status", [new StateMoves("Draft", ["Active"]), new StateMoves("Active", ["Discontinued"])])],
            ReadonlyWhen = new CondCompare("status", CondOp.Eq, "Discontinued"),
        };
        var order = new EntityDef("orders", "Order",
        [
            F("orders", "Order", "note", FieldType.String),
            F("orders", "Order", "status", FieldType.Enum, values: ["Draft", "Submitted"], readOnly: true, defaultValue: "Draft"),
        ])
        {
            StateMachines = [new StateMachineDef("status", [new StateMoves("Draft", ["Submitted"])])],
        };
        var draft = new CondCompare("status", CondOp.Eq, "Draft");
        var catalogue = new FeatureDef("catalogue", "Catalogue", [brand, category, product])
        {
            Commands =
            [
                new CommandDef("PublishProduct", "catalogue", "Catalogue.Product", CommandKind.Custom,
                    new TransitionDef("status", ["Draft"], "Active"), null, [], [], []),
                new CommandDef("DiscontinueProduct", "catalogue", "Catalogue.Product", CommandKind.Custom,
                    new TransitionDef("status", ["Active"], "Discontinued"), null, [], [], []),
            ],
        };
        var orders = new FeatureDef("orders", "Orders", [order])
        {
            Commands =
            [
                new CommandDef("SubmitOrder", "orders", "Orders.Order", CommandKind.Custom,
                    new TransitionDef("status", ["Draft"], "Submitted"), null, [], [], []),
                new CommandDef("UpdateOrder", "orders", "Orders.Order", CommandKind.Update, null, draft, [], [], []),
                new CommandDef("DeleteOrder", "orders", "Orders.Order", CommandKind.Delete, null, draft, [], [], []),
            ],
        };
        return new AppModel("backoffice", "Back office", [catalogue, orders], new DataSourceDef("default", "postgresql", null));
    }
}

/// <summary>Shared fixture of the lifecycle tests: a migrated database for <see cref="LifecycleModel"/> and helpers.</summary>
public abstract class LifecycleTestBase : IDisposable
{
    private protected readonly MigrationTestSupport.Workspace Ws = new();
    protected readonly AppModel Model = LifecycleModel.Build();
    protected readonly RecordService Service;

    protected LifecycleTestBase()
    {
        var snapshot = ModelSnapshot.From(Model.Entities);
        var plan = ScriptWriter.Plan(Ws.Provider, Ws.PostgreSqlDir, ModelSnapshot.Empty, snapshot);
        ScriptWriter.Write(Ws.PostgreSqlDir, plan.Script!);
        Assert.True(new MigrationRunner(Ws.Provider).Migrate(Ws.PostgreSqlDir).Succeeded);
        Service = new RecordService(Ws.Provider, Model);
    }

    public void Dispose()
    {
        Ws.Dispose();
        GC.SuppressFinalize(this);
    }

    protected EntityDef E(string qualified) => Model.FindEntity(qualified)!;
    protected EntityDef ProductEntity => E("Catalogue.Product");
    protected EntityDef BrandEntity => E("Catalogue.Brand");
    protected EntityDef CategoryEntity => E("Catalogue.Category");
    protected EntityDef OrderEntity => E("Orders.Order");

    protected static JsonElement Json(string s) => JsonDocument.Parse(s).RootElement;

    protected long Create(EntityDef entity, string json)
    {
        var r = Service.Create(entity, Json(json));
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        return (long)r.Record!["id"]!;
    }

    protected long Brand(string name) => Create(BrandEntity, $$"""{"name":"{{name}}"}""");

    protected long Category(string name, long? parent = null) =>
        Create(CategoryEntity, $$"""{"name":"{{name}}","parent":{{(parent is { } p ? p.ToString() : "null")}}}""");

    protected static string ProductBody(string sku, long brand, string price = "1299.00", long? category = null) =>
        $$"""{"sku":"{{sku}}","name":"OLED TV","brand":{{brand}},"category":{{(category is { } c ? c.ToString() : "null")}},"price":"{{price}}"}""";

    protected long Product(string sku, long brand, long? category = null) => Create(ProductEntity, ProductBody(sku, brand, category: category));

    protected long Order(string note = "first") => Create(OrderEntity, $$"""{"note":"{{note}}"}""");

    protected void Exec(string sql)
    {
        using var c = Ws.Provider.Connections.Open();
        TestSupport.Exec(c, sql);
    }

    protected object? Scalar(string sql)
    {
        using var c = Ws.Provider.Connections.Open();
        return TestSupport.Scalar(c, sql);
    }

    /// <summary>Moves a record to <paramref name="state"/> behind the service's back (the command engine is group 8's).</summary>
    protected void SetState(string table, long id, string state) =>
        Exec($"UPDATE \"{table}\" SET \"status\" = '{state}' WHERE \"id\" = {id}");

    protected int Count(string table) => Convert.ToInt32(Scalar($"SELECT COUNT(*) FROM \"{table}\""));

    protected string Read(EntityDef entity, long id) => JsonSerializer.Serialize(RecordJson.ToJson(entity, Service.Get(entity, id)!));
}

/// <summary>Port of the SQLite StateFieldTests. State fields and readonlyWhen in RecordService (design D6; commands spec "State fields change only through
/// commands" and "Read-only records").</summary>
public class StateFieldTests : LifecycleTestBase
{
    [PostgresFact]
    public void New_product_starts_as_Draft()
    {
        var lumina = Brand("Lumina");
        var r = Service.Create(ProductEntity, Json(ProductBody("TV-55-OLED", lumina)));
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        Assert.Equal("Draft", r.Record!["status"]);
        Assert.Equal("Draft", Service.Get(ProductEntity, (long)r.Record["id"]!)!["status"]);
    }

    [PostgresFact]
    public void Status_in_a_create_body()
    {
        var lumina = Brand("Lumina");
        var body = $$"""{"sku":"TV-55-OLED","name":"OLED TV","brand":{{lumina}},"price":"1299.00","status":"Active"}""";
        var r = Service.Create(ProductEntity, Json(body));
        Assert.False(r.IsValid);
        Assert.Null(r.Record);
        var e = Assert.Single(r.Errors);
        Assert.Equal(new FieldError("status", "readOnly", "Status changes only through commands."), e);
        Assert.Equal(0, Count("catalogue_product"));
    }

    [PostgresFact]
    public void Status_null_in_a_create_body_is_read_only_too()
    {
        var lumina = Brand("Lumina");
        var body = $$"""{"sku":"TV-55-OLED","name":"OLED TV","brand":{{lumina}},"status":null}""";
        var r = Service.Create(ProductEntity, Json(body));
        Assert.Equal(["status:readOnly"], r.Errors.Select(x => $"{x.Field}:{x.Code}"));
        Assert.Equal(0, Count("catalogue_product"));
    }

    [PostgresFact]
    public void Update_keeps_the_state()
    {
        var lumina = Brand("Lumina");
        var id = Product("TV-55-OLED", lumina);
        SetState("catalogue_product", id, "Active");
        var r = Service.Update(ProductEntity, id, Json(ProductBody("TV-55-OLED", lumina, "1199.00")));
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        Assert.False(r.NotAvailable);
        Assert.Equal("Active", r.Record!["status"]);
        Assert.Equal(1199.00m, r.Record["price"]);
        Assert.Equal("Active", Service.Get(ProductEntity, id)!["status"]);
    }

    [PostgresFact]
    public void Status_in_an_update_body_is_refused_and_nothing_written()
    {
        var lumina = Brand("Lumina");
        var id = Product("TV-55-OLED", lumina);
        var before = Read(ProductEntity, id);
        var body = $$"""{"sku":"TV-55-OLED","name":"OLED TV","brand":{{lumina}},"price":"1.00","status":"Active"}""";
        var r = Service.Update(ProductEntity, id, Json(body));
        Assert.False(r.IsValid);
        Assert.False(r.NotAvailable);
        Assert.Equal(new FieldError("status", "readOnly", "Status changes only through commands."), Assert.Single(r.Errors));
        Assert.Equal(before, Read(ProductEntity, id));
    }

    [PostgresFact]
    public void Discontinued_product()
    {
        var lumina = Brand("Lumina");
        var id = Product("TV-55-OLED", lumina);
        SetState("catalogue_product", id, "Discontinued");
        var before = Read(ProductEntity, id);
        var r = Service.Update(ProductEntity, id, Json(ProductBody("TV-55-OLED", lumina, "1199.00")));
        Assert.False(r.IsValid);
        Assert.True(r.NotAvailable);
        Assert.False(r.NotFound);
        Assert.Null(r.Record);
        Assert.Equal(new FieldError(null, "notAvailable", $"Update is not available for Product {id}."), Assert.Single(r.Errors));
        Assert.Equal(before, Read(ProductEntity, id));
    }

    [PostgresFact]
    public void Active_product_can_still_be_updated_under_readonlyWhen()
    {
        var lumina = Brand("Lumina");
        var id = Product("TV-55-OLED", lumina);
        SetState("catalogue_product", id, "Active");
        Assert.True(Service.Update(ProductEntity, id, Json(ProductBody("TV-55-OLED", lumina, "1.00"))).IsValid);
    }

    [PostgresFact]
    public void Explicit_update_availableWhen_refuses_a_submitted_order()
    {
        var draft = Order("draft");
        var submitted = Order("submitted");
        SetState("orders_order", submitted, "Submitted");

        var ok = Service.Update(OrderEntity, draft, Json("""{"note":"changed"}"""));
        Assert.True(ok.IsValid, string.Join("; ", ok.Errors));
        Assert.Equal("changed", ok.Record!["note"]);

        var r = Service.Update(OrderEntity, submitted, Json("""{"note":"changed"}"""));
        Assert.True(r.NotAvailable);
        Assert.Equal("notAvailable", Assert.Single(r.Errors).Code);
        Assert.Equal("submitted", Service.Get(OrderEntity, submitted)!["note"]);
    }

    [PostgresFact]
    public void Missing_record_wins_over_readonlyWhen()
    {
        var r = Service.Update(ProductEntity, 999, Json(ProductBody("TV-55-OLED", 1)));
        Assert.True(r.NotFound);
        Assert.False(r.NotAvailable);
    }
}
