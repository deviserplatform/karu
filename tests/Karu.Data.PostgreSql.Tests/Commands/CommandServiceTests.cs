using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Dapper;
using Karu.Data.Commands;
using Karu.Data.Dialect;
using Karu.Data.Records;
using Karu.Data.Schema;
using Karu.Metamodel;

namespace Karu.Data.PostgreSql.Tests.Commands;

/// <summary>
/// CommandService.Run on PostgreSQL: the port of the SQLite CommandServiceTests, with the same code-built model, data
/// and expectations (CommandShop and CommandScenarios are copied from there; keep the copies in step). Each test runs
/// in a fresh schema.
/// </summary>
public class CommandServiceTests : IDisposable
{
    private readonly PgSchema _schema = new();

    /// <summary>xUnit does not construct the class for a skipped [PostgresFact], so the schema needs no guard.</summary>
    public CommandServiceTests() => CommandShop.CreateTables(_schema.Provider, _schema.Open);

    public void Dispose() => _schema.Dispose();

    private CommandShop.Db D => new(_schema.Provider, _schema.Open);

    [PostgresFact] public void Publish_a_product() => CommandScenarios.Publish_a_product(D);
    [PostgresFact] public void Sets_from_input() => CommandScenarios.Sets_from_input(D);
    [PostgresFact] public void Now_reads_back_equal_to_the_millisecond() => CommandScenarios.Now_reads_back_equal_to_the_millisecond(D);
    [PostgresFact] public void Now_from_the_system_clock_is_truncated_to_milliseconds() => CommandScenarios.Now_from_the_system_clock_is_truncated_to_milliseconds(D);
    [PostgresFact] public void User_holds_the_caller_name() => CommandScenarios.User_holds_the_caller_name(D);
    [PostgresFact] public void User_longer_than_the_target_max_is_invalid_on_the_target() => CommandScenarios.User_longer_than_the_target_max_is_invalid_on_the_target(D);
    [PostgresFact] public void Unknown_command_or_record() => CommandScenarios.Unknown_command_or_record(D);
    [PostgresFact] public void Soft_deleted_record_is_not_found() => CommandScenarios.Soft_deleted_record_is_not_found(D);
    [PostgresFact] public void Wrong_state() => CommandScenarios.Wrong_state(D);
    [PostgresFact] public void Missing_input() => CommandScenarios.Missing_input(D);
    [PostgresFact] public void Unknown_input_key() => CommandScenarios.Unknown_input_key(D);
    [PostgresFact] public void Non_object_body_is_invalid() => CommandScenarios.Non_object_body_is_invalid(D);
    [PostgresFact] public void Condition_false() => CommandScenarios.Condition_false(D);
    [PostgresFact] public void Several_sources_run_from_each_and_a_second_run_is_not_available() => CommandScenarios.Several_sources(D);

    /// <summary>A real concurrent change: a second connection (its own pool) commits the state change after the
    /// availability check and before the guarded write. Under READ COMMITTED the guarded UPDATE re-reads the committed
    /// row, its <c>status IN (...)</c> guard misses, and the command writes nothing; the concurrent change stays.</summary>
    [PostgresFact]
    public void Guard_that_misses_because_of_a_concurrent_state_change_is_not_available()
    {
        var other = _schema.NewProvider();
        CommandScenarios.Guard_misses_on_a_concurrent_state_change(D,
            (id, entity) => (_, _) =>
            {
                using var c = other.Connections.Open();
                Assert.Equal(1, c.Execute($"UPDATE \"{entity.Table}\" SET \"status\" = 'Discontinued' WHERE \"id\" = {id}"));
            },
            expectedStateAfter: "Discontinued");
    }
}

/// <summary>The command fixture: a catalogue (Product lifecycle, Ticket with a nullable note) and an orders feature
/// (Order with several sources), the pilot permissions, and the seeding helpers.</summary>
internal static class CommandShop
{
    internal sealed record Db(IDialectProvider Provider, Func<DbConnection> Open);

    public static readonly string[] Roles = ["Sales", "Warehouse", "Support", "Manager", "Finance", "Admin"];

    private static FieldDef F(string feature, string entity, string name, FieldType type, bool required = false,
        bool unique = false, decimal? max = null, IReadOnlyList<string>? values = null, bool readOnly = false,
        string? defaultValue = null) =>
        new(name, type, Naming.Column(name), Label.ForField(feature, entity, name), required: required, unique: unique,
            max: max, enumValues: values, readOnly: readOnly, defaultValue: defaultValue);

    private static EntityPermissions Perm(string[] read, string[] create, string[] update, string[] delete) =>
        new(read, create, update, delete);

    public static EntityDef Product { get; } = new("catalogue", "Product",
    [
        F("catalogue", "Product", "sku", FieldType.String, required: true, unique: true, max: 32),
        F("catalogue", "Product", "name", FieldType.String, required: true, max: 200),
        F("catalogue", "Product", "status", FieldType.Enum, required: true, values: ["Draft", "Active", "Discontinued"],
            readOnly: true, defaultValue: "Draft"),
        F("catalogue", "Product", "publishedBy", FieldType.String, max: 12),
        F("catalogue", "Product", "archivedAt", FieldType.DateTime),
    ])
    {
        StateMachines = [new StateMachineDef("status", [new StateMoves("Draft", ["Active"]), new StateMoves("Active", ["Discontinued"])])],
        ReadonlyWhen = new CondCompare("status", CondOp.Eq, "Discontinued"),
        Permissions = Perm(["Sales", "Warehouse", "Support", "Manager"], ["Manager"], ["Manager"], ["Admin"]),
    };

    /// <summary>The parity entity: a nullable note, read-only while the note is "locked" (ADR-0002: a null note makes
    /// <c>not(note = locked)</c> false, so it counts as read-only). No permissions: only the unrestricted caller.</summary>
    public static EntityDef Ticket { get; } = new("catalogue", "Ticket",
    [
        F("catalogue", "Ticket", "title", FieldType.String, required: true),
        F("catalogue", "Ticket", "note", FieldType.String),
        F("catalogue", "Ticket", "confirmedAt", FieldType.DateTime),
    ])
    {
        ReadonlyWhen = new CondCompare("note", CondOp.Eq, "locked"),
    };

    public static EntityDef Order { get; } = new("orders", "Order",
    [
        F("orders", "Order", "number", FieldType.String, required: true),
        F("orders", "Order", "status", FieldType.Enum, required: true, values: ["Draft", "Submitted", "Approved", "Cancelled"],
            readOnly: true, defaultValue: "Draft"),
        F("orders", "Order", "decisionReason", FieldType.String, max: 200),
        F("orders", "Order", "decidedAt", FieldType.DateTime),
        F("orders", "Order", "decidedOn", FieldType.Date),
        F("orders", "Order", "decidedBy", FieldType.String, max: 50),
    ])
    {
        StateMachines = [new StateMachineDef("status",
        [
            new StateMoves("Draft", ["Submitted", "Cancelled"]),
            new StateMoves("Submitted", ["Approved", "Cancelled"]),
            new StateMoves("Approved", ["Cancelled"]),
        ])],
        Permissions = Perm(["Sales", "Support", "Manager"], ["Sales"], ["Sales"], ["Manager"]),
    };

    private static CommandDef Cmd(string name, string feature, string entity, TransitionDef? transition,
        ConditionDef? availableWhen = null, IReadOnlyList<FieldDef>? input = null, IReadOnlyList<SetDef>? sets = null,
        IReadOnlyList<string>? roles = null) =>
        new(name, feature, entity, CommandKind.Custom, transition, availableWhen, input ?? [], sets ?? [], roles ?? []);

    public static readonly CommandDef PublishProduct = Cmd("PublishProduct", "catalogue", "Catalogue.Product",
        new TransitionDef("status", ["Draft"], "Active"), sets: [new SetDef("publishedBy", SetToken.User)], roles: ["Manager"]);
    public static readonly CommandDef DiscontinueProduct = Cmd("DiscontinueProduct", "catalogue", "Catalogue.Product",
        new TransitionDef("status", ["Active"], "Discontinued"), roles: ["Manager"]);
    public static readonly CommandDef ArchiveProduct = Cmd("ArchiveProduct", "catalogue", "Catalogue.Product", null,
        availableWhen: new CondCompare("status", CondOp.Eq, "Discontinued"),
        sets: [new SetDef("archivedAt", SetToken.Now)], roles: ["Finance"]);
    public static readonly CommandDef ConfirmTicket = Cmd("ConfirmTicket", "catalogue", "Catalogue.Ticket", null,
        availableWhen: new CondCompare("note", CondOp.StartsWith, "ok"), sets: [new SetDef("confirmedAt", SetToken.Now)]);

    public static readonly CommandDef SubmitOrder = Cmd("SubmitOrder", "orders", "Orders.Order",
        new TransitionDef("status", ["Draft"], "Submitted"), roles: ["Sales"]);
    public static readonly CommandDef CancelOrder = Cmd("CancelOrder", "orders", "Orders.Order",
        new TransitionDef("status", ["Draft", "Submitted", "Approved"], "Cancelled"),
        input: [new FieldDef("reason", FieldType.String, Naming.Column("reason"), new Label("orders.CancelOrder.reason", "Reason"),
            required: true, max: 200)],
        sets:
        [
            new SetDef("decisionReason", SetToken.Input("reason")), new SetDef("decidedAt", SetToken.Now),
            new SetDef("decidedOn", SetToken.Now), new SetDef("decidedBy", SetToken.User),
        ],
        roles: ["Support"]);
    /// <summary>Declared after CancelOrder on purpose: _actions follow declaration order, not name order.</summary>
    public static readonly CommandDef ApproveOrder = Cmd("ApproveOrder", "orders", "Orders.Order",
        new TransitionDef("status", ["Submitted"], "Approved"), roles: ["Manager"]);
    /// <summary>The explicit delete: only drafts.</summary>
    public static readonly CommandDef DeleteOrder = new("DeleteOrder", "orders", "Orders.Order", CommandKind.Delete, null,
        new CondCompare("status", CondOp.Eq, "Draft"), [], [], []);

    public static EntityDef[] Entities => [Product, Ticket, Order];

    /// <summary>The model; <paramref name="accessChecks"/> false declares no roles, which turns access checks off.</summary>
    public static AppModel Model(bool accessChecks = true) => new("shop", "Shop",
        [
            new FeatureDef("catalogue", "Catalogue", [Product, Ticket], [])
                { Commands = [PublishProduct, DiscontinueProduct, ArchiveProduct, ConfirmTicket] },
            new FeatureDef("orders", "Orders", [Order], [])
                { Commands = [SubmitOrder, CancelOrder, ApproveOrder, DeleteOrder] },
        ],
        new DataSourceDef("default", "postgresql", null))
    { Roles = accessChecks ? Roles : [] };

    public static Caller As(string name, params string[] roles) => new(name, new HashSet<string>(roles));

    public static void CreateTables(IDialectProvider provider, Func<DbConnection> open)
    {
        using var c = open();
        foreach (var e in Entities)
            TestSupport.Exec(c, string.Join("\n", SchemaOperation.ForNewEntity(e).Select(provider.Ddl.Render)));
    }

    /// <summary>Inserts a row with the given typed values (state included) through IWriteBuilder.Insert, so the seed does
    /// not depend on RecordService.Create's handling of state fields.</summary>
    public static long Insert(Db db, EntityDef entity, params (string Field, object? Value)[] values)
    {
        var stored = values.ToDictionary(v => v.Field, v => db.Provider.Values.ToDb(entity.Field(v.Field)!, v.Value));
        var insert = db.Provider.Writes.Insert(entity, stored);
        using var c = db.Open();
        return Convert.ToInt64(c.ExecuteScalar(insert.Sql, new DynamicParameters(insert.Parameters)), CultureInfo.InvariantCulture);
    }

    public static long NewProduct(Db db, string sku, string status) =>
        Insert(db, Product, ("sku", sku), ("name", "Product " + sku), ("status", status));

    public static long NewOrder(Db db, string number, string status) =>
        Insert(db, Order, ("number", number), ("status", status));

    public static long NewTicket(Db db, string title, string? note) =>
        Insert(db, Ticket, ("title", title), ("note", note));

    public static void SoftDelete(Db db, EntityDef entity, long id)
    {
        var sql = db.Provider.Writes.SoftDelete(entity, id, db.Provider.Values.ToDb(entity.DeletedAt, new DateTime(2026, 10, 29, 10, 0, 0, DateTimeKind.Utc))!);
        using var c = db.Open();
        Assert.Equal(1, c.Execute(sql.Sql, new DynamicParameters(sql.Parameters)));
    }

    public static Karu.Data.Records.Record Read(Db db, AppModel model, EntityDef entity, long id) =>
        new RecordService(db.Provider, model).Get(entity, id) ?? throw new InvalidOperationException($"{entity.Name} {id} is not live");

    public static JsonElement Json(string s) => JsonDocument.Parse(s).RootElement;
}

/// <summary>A fixed clock for <c>$now</c>.</summary>
internal sealed class FixedTime(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

/// <summary>The scenarios and expectations shared by both dialects.</summary>
internal static class CommandScenarios
{
    private static readonly Caller Manager = CommandShop.As("mia", "Manager", "Sales");
    private static readonly Caller Support = CommandShop.As("sam", "Support");

    private static CommandService Service(CommandShop.Db db, AppModel model, TimeProvider? time = null) => new(db.Provider, model, time);

    private static string Errors(CommandResult r) => string.Join("; ", r.Errors);

    public static void Publish_a_product(CommandShop.Db db)
    {
        var model = CommandShop.Model();
        var id = CommandShop.NewProduct(db, "TV-1", "Draft");

        var r = Service(db, model).Run(CommandShop.PublishProduct, id, default, Manager);

        Assert.True(r.IsOk, Errors(r));
        Assert.Equal(CommandStatus.Ok, r.Status);
        Assert.Empty(r.Errors);
        Assert.Equal("Active", r.Record!["status"]);
        Assert.Equal(id, r.Record["id"]);
        Assert.Equal("Active", CommandShop.Read(db, model, CommandShop.Product, id)["status"]);
    }

    public static void Sets_from_input(CommandShop.Db db)
    {
        var model = CommandShop.Model();
        var id = CommandShop.NewOrder(db, "SO-3", "Draft");

        var r = Service(db, model).Run(CommandShop.CancelOrder, id, CommandShop.Json("""{ "reason": "Customer called" }"""), Support);

        Assert.True(r.IsOk, Errors(r));
        Assert.Equal("Cancelled", r.Record!["status"]);
        Assert.Equal("Customer called", r.Record["decisionReason"]);
        var stored = CommandShop.Read(db, model, CommandShop.Order, id);
        Assert.Equal("Cancelled", stored["status"]);
        Assert.Equal("Customer called", stored["decisionReason"]);
    }

    public static void Now_reads_back_equal_to_the_millisecond(CommandShop.Db db)
    {
        var model = CommandShop.Model();
        var id = CommandShop.NewOrder(db, "SO-4", "Submitted");
        // 23:59 UTC is already the next day in CET: the date field takes the UTC date.
        var clock = new FixedTime(new DateTimeOffset(2026, 10, 31, 23, 59, 58, TimeSpan.Zero).AddTicks(1234567));

        var r = Service(db, model, clock).Run(CommandShop.CancelOrder, id, CommandShop.Json("""{ "reason": "Late" }"""), Support);

        Assert.True(r.IsOk, Errors(r));
        var expected = new DateTime(2026, 10, 31, 23, 59, 58, 123, DateTimeKind.Utc);
        foreach (var record in new[] { r.Record!, CommandShop.Read(db, model, CommandShop.Order, id) })
        {
            var at = Assert.IsType<DateTime>(record["decidedAt"]);
            Assert.Equal(DateTimeKind.Utc, at.Kind);
            Assert.Equal(expected, at);
            Assert.Equal(expected.Ticks, at.Ticks);
            Assert.Equal(new DateOnly(2026, 10, 31), record["decidedOn"]);
            Assert.Equal("2026-10-31T23:59:58.123Z", RecordJson.Format(CommandShop.Order.Field("decidedAt")!, at));
        }
    }

    public static void Now_from_the_system_clock_is_truncated_to_milliseconds(CommandShop.Db db)
    {
        var model = CommandShop.Model();
        var id = CommandShop.NewOrder(db, "SO-5", "Draft");
        var before = DateTime.UtcNow.AddMilliseconds(-1);

        var r = Service(db, model).Run(CommandShop.CancelOrder, id, CommandShop.Json("""{ "reason": "Now" }"""), Support);

        Assert.True(r.IsOk, Errors(r));
        var at = (DateTime)CommandShop.Read(db, model, CommandShop.Order, id)["decidedAt"]!;
        Assert.Equal(at, (DateTime)r.Record!["decidedAt"]!);
        Assert.Equal(0, at.Ticks % TimeSpan.TicksPerMillisecond);
        Assert.InRange(at, before, DateTime.UtcNow);
    }

    public static void User_holds_the_caller_name(CommandShop.Db db)
    {
        var model = CommandShop.Model();
        var product = CommandShop.NewProduct(db, "TV-6", "Draft");
        var order = CommandShop.NewOrder(db, "SO-6", "Approved");

        var p = Service(db, model).Run(CommandShop.PublishProduct, product, default, Manager);
        var o = Service(db, model).Run(CommandShop.CancelOrder, order, CommandShop.Json("""{ "reason": "Duplicate" }"""), Support);

        Assert.True(p.IsOk, Errors(p));
        Assert.True(o.IsOk, Errors(o));
        Assert.Equal("mia", CommandShop.Read(db, model, CommandShop.Product, product)["publishedBy"]);
        Assert.Equal("sam", CommandShop.Read(db, model, CommandShop.Order, order)["decidedBy"]);
    }

    public static void User_longer_than_the_target_max_is_invalid_on_the_target(CommandShop.Db db)
    {
        var model = CommandShop.Model();
        var id = CommandShop.NewProduct(db, "TV-7", "Draft");

        var r = Service(db, model).Run(CommandShop.PublishProduct, id, default, CommandShop.As("maximilian.long", "Manager"));

        Assert.Equal(CommandStatus.Invalid, r.Status);
        Assert.Null(r.Record);
        var e = Assert.Single(r.Errors);
        Assert.Equal(("publishedBy", "maxLength"), (e.Field, e.Code));
        var stored = CommandShop.Read(db, model, CommandShop.Product, id);
        Assert.Equal("Draft", stored["status"]);
        Assert.Null(stored["publishedBy"]);
    }

    public static void Unknown_command_or_record(CommandShop.Db db)
    {
        var model = CommandShop.Model();
        CommandShop.NewProduct(db, "TV-8", "Draft");

        Assert.Null(model.FindCommand("catalogue", "PublishProdct"));
        Assert.Same(CommandShop.PublishProduct, model.FindCommand("catalogue", "PublishProduct"));
        var r = Service(db, model).Run(CommandShop.PublishProduct, 999, default, Manager);

        Assert.Equal(CommandStatus.NotFound, r.Status);
        Assert.Null(r.Record);
        Assert.Equal(new FieldError(null, "notFound", "Product 999 was not found."), Assert.Single(r.Errors));
    }

    public static void Soft_deleted_record_is_not_found(CommandShop.Db db)
    {
        var model = CommandShop.Model();
        var id = CommandShop.NewOrder(db, "SO-9", "Draft");
        CommandShop.SoftDelete(db, CommandShop.Order, id);

        // NotFound comes before the input check: the empty body would otherwise be a missing reason.
        var r = Service(db, model).Run(CommandShop.CancelOrder, id, CommandShop.Json("{}"), Support);

        Assert.Equal(CommandStatus.NotFound, r.Status);
        Assert.Equal(new FieldError(null, "notFound", $"Order {id} was not found."), Assert.Single(r.Errors));
    }

    public static void Wrong_state(CommandShop.Db db)
    {
        var model = CommandShop.Model();
        var id = CommandShop.NewProduct(db, "TV-10", "Active");

        var r = Service(db, model).Run(CommandShop.PublishProduct, id, default, Manager);

        Assert.Equal(CommandStatus.NotAvailable, r.Status);
        Assert.Null(r.Record);
        Assert.Equal(new FieldError(null, "notAvailable", $"Publish product is not available for Product {id} in state Active."),
            Assert.Single(r.Errors));
        var stored = CommandShop.Read(db, model, CommandShop.Product, id);
        Assert.Equal("Active", stored["status"]);
        Assert.Null(stored["publishedBy"]);
    }

    public static void Missing_input(CommandShop.Db db)
    {
        var model = CommandShop.Model();
        var id = CommandShop.NewOrder(db, "SO-11", "Draft");

        var r = Service(db, model).Run(CommandShop.CancelOrder, id, CommandShop.Json("{}"), Support);

        Assert.Equal(CommandStatus.Invalid, r.Status);
        var e = Assert.Single(r.Errors);
        Assert.Equal(("reason", "required"), (e.Field, e.Code));
        Assert.Equal("Reason is required.", e.Message);
        AssertOrderUnchanged(db, model, id);
    }

    public static void Unknown_input_key(CommandShop.Db db)
    {
        var model = CommandShop.Model();
        var id = CommandShop.NewOrder(db, "SO-12", "Draft");

        var r = Service(db, model).Run(CommandShop.CancelOrder, id, CommandShop.Json("""{ "reason": "Changed mind", "status": "Draft" }"""), Support);

        Assert.Equal(CommandStatus.Invalid, r.Status);
        Assert.Equal(new FieldError("status", "unknownField", "Cancel order has no field 'status'."), Assert.Single(r.Errors));
        AssertOrderUnchanged(db, model, id);
    }

    public static void Non_object_body_is_invalid(CommandShop.Db db)
    {
        var model = CommandShop.Model();
        var id = CommandShop.NewOrder(db, "SO-13", "Draft");

        var r = Service(db, model).Run(CommandShop.CancelOrder, id, CommandShop.Json("[]"), Support);

        Assert.Equal(CommandStatus.Invalid, r.Status);
        var e = Assert.Single(r.Errors);
        Assert.Equal((null, "type"), (e.Field, e.Code));
        AssertOrderUnchanged(db, model, id);
    }

    public static void Condition_false(CommandShop.Db db)
    {
        var model = CommandShop.Model();
        var id = CommandShop.NewProduct(db, "TV-14", "Active");

        var r = Service(db, model).Run(CommandShop.ArchiveProduct, id, default, CommandShop.As("fin", "Finance"));

        Assert.Equal(CommandStatus.NotAvailable, r.Status);
        Assert.Equal(new FieldError(null, "notAvailable", $"Archive product is not available for Product {id} in state Active."),
            Assert.Single(r.Errors));
        Assert.Null(CommandShop.Read(db, model, CommandShop.Product, id)["archivedAt"]);

        // Condition true: the sets-only command runs and leaves the state alone.
        var discontinued = CommandShop.NewProduct(db, "TV-15", "Discontinued");
        var ok = Service(db, model).Run(CommandShop.ArchiveProduct, discontinued, default, CommandShop.As("fin", "Finance"));
        Assert.True(ok.IsOk, Errors(ok));
        Assert.Equal("Discontinued", ok.Record!["status"]);
        Assert.IsType<DateTime>(ok.Record["archivedAt"]);
    }

    public static void Several_sources(CommandShop.Db db)
    {
        var model = CommandShop.Model();
        var service = Service(db, model);
        foreach (var from in new[] { "Draft", "Submitted", "Approved" })
        {
            var id = CommandShop.NewOrder(db, "SO-" + from, from);
            var r = service.Run(CommandShop.CancelOrder, id, CommandShop.Json("""{ "reason": "x" }"""), Support);
            Assert.True(r.IsOk, from + ": " + Errors(r));
            Assert.Equal("Cancelled", r.Record!["status"]);

            var again = service.Run(CommandShop.CancelOrder, id, CommandShop.Json("""{ "reason": "y" }"""), Support);
            Assert.Equal(CommandStatus.NotAvailable, again.Status);
            Assert.Equal($"Cancel order is not available for Order {id} in state Cancelled.", Assert.Single(again.Errors).Message);
            Assert.Equal("x", CommandShop.Read(db, model, CommandShop.Order, id)["decisionReason"]);
        }
    }

    /// <summary>The availability check passes (Draft), then the state changes before the guarded write: the write
    /// affects no row, the result is NotAvailable naming the new state, and the command wrote nothing.</summary>
    public static void Guard_misses_on_a_concurrent_state_change(CommandShop.Db db,
        Func<long, EntityDef, Action<DbConnection, DbTransaction>> concurrentChange, string expectedStateAfter)
    {
        var model = CommandShop.Model();
        var id = CommandShop.NewProduct(db, "TV-16", "Draft");
        var service = new CommandService(db.Provider, model) { BeforeWrite = concurrentChange(id, CommandShop.Product) };

        var r = service.Run(CommandShop.PublishProduct, id, default, Manager);

        Assert.Equal(CommandStatus.NotAvailable, r.Status);
        Assert.Null(r.Record);
        Assert.Equal(new FieldError(null, "notAvailable", $"Publish product is not available for Product {id} in state Discontinued."),
            Assert.Single(r.Errors));
        var stored = CommandShop.Read(db, model, CommandShop.Product, id);
        Assert.Equal(expectedStateAfter, stored["status"]);
        Assert.Null(stored["publishedBy"]);
    }

    private static void AssertOrderUnchanged(CommandShop.Db db, AppModel model, long id)
    {
        var stored = CommandShop.Read(db, model, CommandShop.Order, id);
        Assert.Equal("Draft", stored["status"]);
        Assert.Null(stored["decisionReason"]);
        Assert.Null(stored["decidedAt"]);
        Assert.Null(stored["decidedOn"]);
        Assert.Null(stored["decidedBy"]);
    }
}
