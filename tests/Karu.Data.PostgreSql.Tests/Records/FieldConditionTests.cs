using System.Data.Common;
using System.Text.Json;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Records;
using Karu.Data.Schema;
using Karu.Metamodel;

namespace Karu.Data.PostgreSql.Tests.Records;

/// <summary>
/// add-conditions-audit-row-filter group 8 on PostgreSQL (field-conditions spec; design D5, D6): requiredWhen and field
/// readonlyWhen through RecordService with a code-built model. The SQLite project runs the same scenarios (FieldConditionShop and
/// FieldConditionScenarios are copied there; keep the copies in step).
/// </summary>
public class FieldConditionTests : IDisposable
{
    private readonly PgSchema _schema = new();

    public FieldConditionTests() => FieldConditionShop.CreateTables(_schema.Provider, _schema.Open);

    public void Dispose() => _schema.Dispose();

    private FieldConditionShop.Db D => new(_schema.Provider, _schema.Open);

    [PostgresFact] public void Required_when_holds_on_create() => FieldConditionScenarios.Required_when_holds_on_create(D);
    [PostgresFact] public void Required_when_false_on_create() => FieldConditionScenarios.Required_when_false_on_create(D);
    [PostgresFact] public void Switching_segment_on_update() => FieldConditionScenarios.Switching_segment_on_update(D);
    [PostgresFact] public void Required_errors_follow_field_errors() => FieldConditionScenarios.Required_errors_follow_field_errors(D);
    [PostgresFact] public void Value_field_required_by_part() => FieldConditionScenarios.Value_field_required_by_part(D);
    [PostgresFact] public void Read_only_field_refused() => FieldConditionScenarios.Read_only_field_refused(D);
    [PostgresFact] public void Read_only_field_left_out_keeps_its_value() => FieldConditionScenarios.Read_only_field_left_out_keeps_its_value(D);
    [PostgresFact] public void Read_only_field_sent_as_stored_is_accepted() => FieldConditionScenarios.Read_only_field_sent_as_stored_is_accepted(D);
    [PostgresFact] public void Draft_item_price_changes() => FieldConditionScenarios.Draft_item_price_changes(D);
    [PostgresFact] public void Refusal_wins_over_another_fields_422() => FieldConditionScenarios.Refusal_wins_over_another_fields_422(D);
    [PostgresFact] public void Value_field_read_only_by_part() => FieldConditionScenarios.Value_field_read_only_by_part(D);
    [PostgresFact] public void Create_ignores_field_readonly_condition() => FieldConditionScenarios.Create_ignores_field_readonly_condition(D);
    [PostgresFact] public void Read_only_names_are_fields_in_order() => FieldConditionScenarios.Read_only_names_are_fields_in_order(D);
}

/// <summary>The model of the field condition tests: Item (requiredWhen taxNumber/billing, readonlyWhen price/origin) and
/// Plain (no keyword).</summary>
internal static class FieldConditionShop
{
    internal sealed record Db(IDialectProvider Provider, Func<DbConnection> Open);

    private static FieldDef F(string name, FieldType type, bool required = false, IReadOnlyList<string>? values = null,
        ConditionDef? requiredWhen = null, ConditionDef? readonlyWhen = null, int? max = null) =>
        new(name, type, Naming.Column(name), Label.ForField("shop", "Item", name), required: required, enumValues: values,
            precision: 12, scale: 2, max: max)
        { RequiredWhen = requiredWhen, ReadonlyWhen = readonlyWhen };

    private static readonly ValueObjectDef Address = new("shop", "Address",
    [
        new FieldDef("city", FieldType.String, Naming.Column("city"), Label.ForField("shop", "Address", "city")),
        new FieldDef("country", FieldType.String, Naming.Column("country"), Label.ForField("shop", "Address", "country")),
    ]);

    public static EntityDef Item { get; } = new("shop", "Item",
    [
        F("name", FieldType.String, required: true),
        F("segment", FieldType.Enum, required: true, values: ["Business", "Consumer"]),
        F("taxNumber", FieldType.String, requiredWhen: new CondCompare("segment", CondOp.Eq, "Business"), max: 30),
        F("stage", FieldType.Enum, required: true, values: ["Draft", "Active"]),
        F("price", FieldType.Decimal, readonlyWhen: new CondCompare("stage", CondOp.Eq, "Active")),
        FieldDef.ForValue("billing", Label.ForField("shop", "Item", "billing"), Address) with
        {
            RequiredWhen = new CondCompare("segment", CondOp.Eq, "Business"),
        },
        FieldDef.ForValue("origin", Label.ForField("shop", "Item", "origin"), Address) with
        {
            ReadonlyWhen = new CondCompare("stage", CondOp.Eq, "Active"),
        },
    ]);

    public static EntityDef Plain { get; } = new("shop", "Plain", [F("name", FieldType.String, required: true)]);

    public static AppModel Model { get; } = new("shop", "Shop",
        [new FeatureDef("shop", "Shop", [Item, Plain], []) { ValueObjects = [Address] }],
        new DataSourceDef("default", "postgresql", null));

    public static void CreateTables(IDialectProvider provider, Func<DbConnection> open)
    {
        using var c = open();
        foreach (var e in Model.Entities)
            TestSupport.Exec(c, string.Join("\n", SchemaOperation.ForNewEntity(e).Select(provider.Ddl.Render)));
    }

    public static JsonElement Json(string s) => JsonDocument.Parse(s).RootElement;

    public static object? Column(Db db, EntityDef entity, long id, string column)
    {
        using var c = db.Open();
        var raw = c.ExecuteScalar($"SELECT \"{column}\" FROM \"{entity.Table}\" WHERE \"id\" = {id}");
        return raw is DBNull ? null : raw;
    }
}

internal static class FieldConditionScenarios
{
    private static RecordService Records(FieldConditionShop.Db db) => new(db.Provider, FieldConditionShop.Model);
    private static EntityDef Item => FieldConditionShop.Item;

    private static string Body(string segment = "Consumer", string stage = "Draft", string? price = "10.00", string? tax = null,
        string billing = "null", string origin = "null", string name = "Widget") =>
        "{\"name\":\"" + name + "\",\"segment\":\"" + segment + "\",\"stage\":\"" + stage + "\""
        + (price is null ? "" : ",\"price\":\"" + price + "\"")
        + (tax is null ? "" : ",\"taxNumber\":\"" + tax + "\"")
        + ",\"billing\":" + billing + ",\"origin\":" + origin + "}";

    private static long Create(RecordService records, string body)
    {
        var r = records.Create(Item, FieldConditionShop.Json(body));
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        return (long)r.Record!["id"]!;
    }

    private const string City = "{\"city\":\"Berlin\",\"country\":\"DE\"}";

    // ---- requiredWhen (8.1) ----------------------------------------------------------------------------------------

    public static void Required_when_holds_on_create(FieldConditionShop.Db db)
    {
        var records = Records(db);
        var r = records.Create(Item, FieldConditionShop.Json(Body("Business", billing: City)));
        Assert.False(r.IsValid);
        Assert.Equal([new FieldError("taxNumber", "required", "Tax number is required.")], r.Errors);
        Assert.Equal(0L, Convert.ToInt64(FieldConditionShop.Column(db, Item, 1, "id") ?? 0L));
        Create(records, Body("Business", tax: "DE123", billing: City));
    }

    public static void Required_when_false_on_create(FieldConditionShop.Db db)
    {
        var id = Create(Records(db), Body("Consumer"));
        Assert.Null(FieldConditionShop.Column(db, Item, id, "tax_number"));
    }

    public static void Switching_segment_on_update(FieldConditionShop.Db db)
    {
        var records = Records(db);
        var id = Create(records, Body("Consumer"));
        var r = records.Update(Item, id, FieldConditionShop.Json(Body("Business", billing: City)));
        Assert.False(r.IsValid);
        Assert.Equal([new FieldError("taxNumber", "required", "Tax number is required.")], r.Errors);
        Assert.Equal("Consumer", FieldConditionShop.Column(db, Item, id, "segment"));
        Assert.True(records.Update(Item, id, FieldConditionShop.Json(Body("Business", tax: "DE1", billing: City))).IsValid);
    }

    public static void Required_errors_follow_field_errors(FieldConditionShop.Db db)
    {
        // A field error (name too long for nothing: missing name) stops before requiredWhen is evaluated.
        var records = Records(db);
        var r = records.Create(Item, FieldConditionShop.Json("{\"segment\":\"Business\",\"stage\":\"Draft\"}"));
        Assert.Equal([new FieldError("name", "required", "Name is required.")], r.Errors);
    }

    public static void Value_field_required_by_part(FieldConditionShop.Db db)
    {
        var records = Records(db);
        var r = records.Create(Item, FieldConditionShop.Json(Body("Business", tax: "DE1")));
        Assert.Equal([new FieldError("billing", "required", "Billing is required.")], r.Errors);
        Create(records, Body("Business", tax: "DE1", billing: City));
    }

    // ---- readonlyWhen (8.3) ----------------------------------------------------------------------------------------

    private static long Active(RecordService records) => Create(records, Body(stage: "Active", price: "1299.00", origin: City));

    public static void Read_only_field_refused(FieldConditionShop.Db db)
    {
        var records = Records(db);
        var id = Active(records);
        var r = records.Update(Item, id, FieldConditionShop.Json(Body(stage: "Active", price: "1199.00", origin: City)));
        Assert.True(r.NotAvailable);
        Assert.Equal([new FieldError("price", "notAvailable", "Price of Item Widget cannot be changed now.")], r.Errors);
        Assert.Equal(1299.00m, Convert.ToDecimal(FieldConditionShop.Column(db, Item, id, "price")));
    }

    public static void Read_only_field_left_out_keeps_its_value(FieldConditionShop.Db db)
    {
        var records = Records(db);
        var id = Active(records);
        var r = records.Update(Item, id, FieldConditionShop.Json("{\"name\":\"Widget 2\",\"segment\":\"Consumer\",\"stage\":\"Active\"}"));
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        Assert.Equal("Widget 2", FieldConditionShop.Column(db, Item, id, "name"));
        Assert.Equal(1299.00m, Convert.ToDecimal(FieldConditionShop.Column(db, Item, id, "price")));
        Assert.Equal("Berlin", FieldConditionShop.Column(db, Item, id, "origin_city"));
    }

    public static void Read_only_field_sent_as_stored_is_accepted(FieldConditionShop.Db db)
    {
        var records = Records(db);
        var id = Active(records);
        var r = records.Update(Item, id, FieldConditionShop.Json(Body(stage: "Active", price: "1299.00", origin: City, name: "Renamed")));
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        Assert.Equal("Renamed", FieldConditionShop.Column(db, Item, id, "name"));
    }

    public static void Draft_item_price_changes(FieldConditionShop.Db db)
    {
        var records = Records(db);
        var id = Create(records, Body(price: "10.00"));
        Assert.True(records.Update(Item, id, FieldConditionShop.Json(Body(price: "12.50"))).IsValid);
        Assert.Equal(12.50m, Convert.ToDecimal(FieldConditionShop.Column(db, Item, id, "price")));
    }

    public static void Refusal_wins_over_another_fields_422(FieldConditionShop.Db db)
    {
        var records = Records(db);
        var id = Active(records);
        var r = records.Update(Item, id, FieldConditionShop.Json("{\"name\":\"\",\"segment\":\"Consumer\",\"stage\":\"Active\",\"price\":\"1.00\"}"));
        Assert.True(r.NotAvailable);
        Assert.Equal("price", Assert.Single(r.Errors).Field);
        Assert.Equal("Widget", FieldConditionShop.Column(db, Item, id, "name"));
    }

    public static void Value_field_read_only_by_part(FieldConditionShop.Db db)
    {
        var records = Records(db);
        var id = Active(records);
        var r = records.Update(Item, id, FieldConditionShop.Json(Body(stage: "Active", price: "1299.00", origin: "{\"city\":\"Hamburg\",\"country\":\"DE\"}")));
        Assert.True(r.NotAvailable);
        Assert.Equal([new FieldError("origin", "notAvailable", "Origin of Item Widget cannot be changed now.")], r.Errors);
        Assert.Equal("Berlin", FieldConditionShop.Column(db, Item, id, "origin_city"));
    }

    public static void Create_ignores_field_readonly_condition(FieldConditionShop.Db db)
    {
        // The condition is about a stored record: a create sets every field, whatever the stage it starts in.
        var id = Create(Records(db), Body(stage: "Active", price: "5.00", origin: City));
        Assert.Equal(5.00m, Convert.ToDecimal(FieldConditionShop.Column(db, Item, id, "price")));
    }

    public static void Read_only_names_are_fields_in_order(FieldConditionShop.Db db)
    {
        var records = Records(db);
        var active = Active(records);
        var draft = Create(records, Body());
        var actions = new Karu.Data.Commands.RecordActions(db.Provider, FieldConditionShop.Model);
        Assert.Equal(["price", "origin"], actions.ReadOnlyNames(Item, active));
        Assert.Empty(actions.ReadOnlyNames(Item, draft));
    }
}
