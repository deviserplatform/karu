using System.Text.Json;
using Dapper;
using Karu.Data.Commands;
using Karu.Data.Records;
using Karu.Data.Schema;
using Karu.Extensions;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using MetaKind = Karu.Metamodel.ContractKind;

namespace Karu.Data.Sqlite.Tests;

public sealed class HandlerDataTests : IDisposable
{
    readonly TestSupport.TempDb db = new();
    readonly EntityDef entity = new("shop", "Item",
        [new FieldDef("name", FieldType.String, "name", new Label("shop.item.name", "Name"), required: true, unique: true),
         new FieldDef("day", FieldType.Date, "day", new Label("shop.item.day", "Day")),
         new FieldDef("at", FieldType.DateTime, "at", new Label("shop.item.at", "At")),
         new FieldDef("parent", FieldType.Ref, "parent_id", new Label("shop.item.parent", "Parent"), target: new ReferenceTarget("Shop.Item", "shop_item"))]);
    readonly AppModel model;
    readonly CommandDef command;
    readonly ContractDef contract;
    readonly DataHandler handler = new();
    readonly InProcessInvoker invoker;
    readonly long id;

    public HandlerDataTests()
    {
        command = new("Work", "shop", "Shop.Item", CommandKind.Custom, null, null, [], [], [], handler: "Shop.WorkHandler");
        contract = new("WorkHandler", "shop", MetaKind.CommandHandler, "Shop.Item", null, [], data: new(["Shop.Items", "Shop.ItemsOnDay", "Shop.ItemsAt"], ["Shop.Item"], ["Shop.Work"]));
        model = new("shop", "Shop", [new FeatureDef("shop", "Shop", [entity], [new QueryDef("Items", "shop", "Shop.Item", ["id"], null, []),
            ParameterQuery("ItemsOnDay", "day", FieldType.Date), ParameterQuery("ItemsAt", "at", FieldType.DateTime)])
        { Commands = [command], Contracts = [contract] }], new DataSourceDef("default", "sqlite", null));
        invoker = new([new BoundContract(SchemaMap.Contract(contract, model), handler)]);
        using var connection = db.Open();
        TestSupport.Exec(connection, string.Join("\n", SchemaOperation.ForNewEntity(entity).Select(db.Provider.Ddl.Render)));
        id = new RecordService(db.Provider, model, invoker).Create(entity, JsonSerializer.SerializeToElement(new { name = "root" }), Caller.Unrestricted).Record!["id"] is long newId ? newId : throw new InvalidOperationException();
    }

    static QueryDef ParameterQuery(string name, string field, FieldType type) =>
        new(name, "shop", "Shop.Item", ["id"], new CondCompare(field, CondOp.Eq, new ParamRef(field)), [])
        { Params = [new QueryParamDef(field, new FieldDef(field, type, field, new Label("parameter", field)), true)] };

    public void Dispose() => db.Dispose();
    CommandResult Run() => new CommandService(db.Provider, model, extensions: invoker).Run(command, id, JsonSerializer.SerializeToElement(new { }), new Caller("Alice", new HashSet<string>()) { Subject = "dev:Alice" });
    long Count() { using var c = db.Open(); return c.ExecuteScalar<long>("SELECT COUNT(*) FROM shop_item"); }

    [Fact]
    public void Nested_create_is_visible_to_queries_before_commit()
    {
        handler.Action = (r, c) =>
        {
            Assert.Equal("dev:Alice", c.User);
            var child = c.Data.Create("Item", new Dictionary<string, object?> { ["name"] = "nested" });
            Assert.Contains(c.Data.Query("Items").Rows, row => row.Id == child);
            return HandlerResult.Ok;
        };
        Assert.True(Run().IsOk);
        Assert.Equal(2, Count());
    }

    [Fact]
    public void Handler_refusal_rolls_back_nested_writes()
    {
        handler.Action = (r, c) => { c.Data.Create("Item", new Dictionary<string, object?> { ["name"] = "nested" }); return HandlerResult.Fail(null, "stop"); };
        Assert.False(Run().IsOk);
        Assert.Equal(1, Count());
    }

    [Fact]
    public void Caught_nested_failure_still_prevents_commit()
    {
        handler.Action = (r, c) =>
        {
            c.Data.Create("Item", new Dictionary<string, object?> { ["name"] = "nested" });
            try { c.Data.Create("Item", new Dictionary<string, object?>()); } catch (HandlerDataException) { }
            return HandlerResult.Ok;
        };
        Assert.False(Run().IsOk);
        Assert.Equal(1, Count());
    }

    [Theory]
    [InlineData("query")]
    [InlineData("create")]
    [InlineData("command")]
    public void Undeclared_operations_are_refused(string operation)
    {
        handler.Action = (r, c) =>
        {
            if (operation == "query") c.Data.Query("Other");
            if (operation == "create") c.Data.Create("Other", new Dictionary<string, object?>());
            if (operation == "command") c.Data.Run("Other", r.Id!.Value);
            return HandlerResult.Ok;
        };
        Assert.False(Run().IsOk);
        Assert.Equal(1, Count());
    }

    [Fact]
    public void Recursive_commands_stop_at_five_levels()
    {
        handler.Action = (r, c) => { c.Data.Run("Work", r.Id!.Value); return HandlerResult.Ok; };
        Assert.False(Run().IsOk);
        Assert.Equal(1, Count());
    }

    [Theory]
    [InlineData("day")]
    [InlineData("at")]
    public void Typed_date_parameters_and_reference_values_round_trip(string field)
    {
        object value = field == "day" ? new DateOnly(2026, 11, 22) : new DateTime(2026, 11, 22, 12, 30, 0, DateTimeKind.Utc);
        handler.Action = (r, c) =>
        {
            c.Data.Create("Item", new Dictionary<string, object?> { ["name"] = "dated", [field] = value, ["parent"] = new RecordRef(id, "root") });
            var rows = c.Data.Query(field == "day" ? "ItemsOnDay" : "ItemsAt", new Dictionary<string, object?> { [field] = value });
            Assert.Equal(id, Assert.Single(rows.Rows).Ref("parent")!.Id);
            return HandlerResult.Ok;
        };
        Assert.True(Run().IsOk);
    }

    sealed class DataHandler : CommandHandler
    {
        public Func<EntityRecord, HandlerContext, HandlerResult> Action { get; set; } = (_, _) => HandlerResult.Ok;
        public override HandlerResult Handle(EntityRecord record, EntityRecord input, HandlerContext context) => Action(record, context);
    }
}

/// <summary>add-handler-child-collections on SQLite; the scenarios are shared with the PostgreSQL project.</summary>
public sealed class HandlerChildCollectionTests : IDisposable
{
    readonly TestSupport.TempDb db = new();
    Karu.Tests.HandlerChildScenarios Scenarios() => new(new(db.Provider, db.Open));
    public void Dispose() => db.Dispose();

    [Fact] public void A_command_reads_and_replaces_the_stored_children() => Scenarios().A_command_reads_and_replaces_the_stored_children();
    [Fact] public void A_handler_change_bypasses_the_collection_readonlyWhen() => Scenarios().A_handler_change_bypasses_the_collection_readonlyWhen();
    [Fact] public void A_child_rule_failure_rolls_back() => Scenarios().A_child_rule_failure_rolls_back();
    [Fact] public void An_invalid_item_fails_the_handler() => Scenarios().An_invalid_item_fails_the_handler();
    [Fact] public void Handler_data_creates_and_reads_roots_with_children() => Scenarios().Handler_data_creates_and_reads_roots_with_children();
    [Fact] public void A_nested_create_with_a_failing_child_rolls_back() => Scenarios().A_nested_create_with_a_failing_child_rolls_back();
    [Fact] public void Create_and_update_handlers_see_and_rewrite_the_submitted_children() => Scenarios().Create_and_update_handlers_see_and_rewrite_the_submitted_children();
}
