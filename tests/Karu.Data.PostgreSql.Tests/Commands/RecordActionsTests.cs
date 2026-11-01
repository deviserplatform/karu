using Karu.Data.Commands;
using Karu.Metamodel;

namespace Karu.Data.PostgreSql.Tests.Commands;

/// <summary>
/// RecordActions.For on PostgreSQL: the port of the SQLite RecordActionsTests, with the same model, data and
/// expectations (ActionScenarios is copied from there; keep the copies in step). Each test runs in a fresh schema.
/// </summary>
public class RecordActionsTests : IDisposable
{
    private readonly PgSchema _schema = new();

    public RecordActionsTests() => CommandShop.CreateTables(_schema.Provider, _schema.Open);

    public void Dispose() => _schema.Dispose();

    private CommandShop.Db D => new(_schema.Provider, _schema.Open);

    [PostgresFact] public void Draft_product_for_a_manager() => ActionScenarios.Draft_product_for_a_manager(D);
    [PostgresFact] public void Read_only_product_for_an_admin() => ActionScenarios.Read_only_product_for_an_admin(D);
    [PostgresFact] public void Read_only_caller() => ActionScenarios.Read_only_caller(D);
    [PostgresFact] public void Access_checks_off_lists_every_action_whose_state_allows_it() => ActionScenarios.Access_checks_off(D);
    [PostgresFact] public void Order_is_update_delete_then_commands_in_declaration_order() => ActionScenarios.Declaration_order(D);
    [PostgresFact] public void Empty_ids_and_soft_deleted_ids() => ActionScenarios.Empty_ids_and_soft_deleted_ids(D);
    [PostgresFact] public void Condition_on_a_nullable_text_field() => ActionScenarios.Condition_on_a_nullable_text_field(D);
}

/// <summary>The scenarios and expectations shared by both dialects.</summary>
internal static class ActionScenarios
{
    private static RecordActions Actions(CommandShop.Db db, AppModel model) => new(db.Provider, model);

    private static void Equal(string[] expected, IReadOnlyList<string> actual) => Assert.Equal(expected, actual.ToArray());

    public static void Draft_product_for_a_manager(CommandShop.Db db)
    {
        var id = CommandShop.NewProduct(db, "TV-7", "Draft");

        var actions = Actions(db, CommandShop.Model()).For(CommandShop.Product, [id], CommandShop.As("mia", "Manager", "Sales"));

        Equal(["update", "PublishProduct"], Assert.Single(actions, kv => kv.Key == id).Value);
    }

    public static void Read_only_product_for_an_admin(CommandShop.Db db)
    {
        var draft = CommandShop.NewProduct(db, "TV-1", "Draft");
        var id = CommandShop.NewProduct(db, "TV-8", "Discontinued");

        var actions = Actions(db, CommandShop.Model()).For(CommandShop.Product, [draft, id], CommandShop.As("ada", "Admin", "Manager"));

        Equal(["delete"], actions[id]);
        Equal(["update", "delete", "PublishProduct"], actions[draft]);
    }

    public static void Read_only_caller(CommandShop.Db db)
    {
        long[] ids = [CommandShop.NewProduct(db, "TV-1", "Draft"), CommandShop.NewProduct(db, "TV-2", "Active"), CommandShop.NewProduct(db, "TV-3", "Discontinued")];

        var actions = Actions(db, CommandShop.Model()).For(CommandShop.Product, ids, CommandShop.As("wes", "Warehouse"));

        Assert.Equal(ids.Order(), actions.Keys.Order());
        Assert.All(actions.Values, Assert.Empty);
    }

    public static void Access_checks_off(CommandShop.Db db)
    {
        var model = CommandShop.Model(accessChecks: false);
        var draft = CommandShop.NewProduct(db, "TV-1", "Draft");
        var active = CommandShop.NewProduct(db, "TV-2", "Active");
        var discontinued = CommandShop.NewProduct(db, "TV-3", "Discontinued");
        var anyone = CommandShop.As("nobody");

        var products = Actions(db, model).For(CommandShop.Product, [draft, active, discontinued], anyone);

        Equal(["update", "delete", "PublishProduct"], products[draft]);
        Equal(["update", "delete", "DiscontinueProduct"], products[active]);
        Equal(["delete", "ArchiveProduct"], products[discontinued]);
        // Caller.Unrestricted gets the same answers.
        Assert.Equal(products.ToDictionary(kv => kv.Key, kv => string.Join(",", kv.Value)),
            Actions(db, model).For(CommandShop.Product, [draft, active, discontinued], Caller.Unrestricted)
                .ToDictionary(kv => kv.Key, kv => string.Join(",", kv.Value)));
    }

    public static void Declaration_order(CommandShop.Db db)
    {
        var model = CommandShop.Model(accessChecks: false);
        var draft = CommandShop.NewOrder(db, "SO-1", "Draft");
        var submitted = CommandShop.NewOrder(db, "SO-2", "Submitted");
        var approved = CommandShop.NewOrder(db, "SO-3", "Approved");
        var cancelled = CommandShop.NewOrder(db, "SO-4", "Cancelled");

        var orders = Actions(db, model).For(CommandShop.Order, [cancelled, approved, submitted, draft], Caller.Unrestricted);

        // DeleteOrder (kind: delete, availableWhen Draft) is the delete action, not a command name of its own.
        Equal(["update", "delete", "SubmitOrder", "CancelOrder"], orders[draft]);
        Equal(["update", "CancelOrder", "ApproveOrder"], orders[submitted]);
        Equal(["update", "CancelOrder"], orders[approved]);
        Equal(["update"], orders[cancelled]);

        // With roles: a Support caller only runs CancelOrder; a Manager may delete drafts and approve.
        var withRoles = CommandShop.Model();
        var support = Actions(db, withRoles).For(CommandShop.Order, [draft, submitted], CommandShop.As("sam", "Support"));
        Equal(["CancelOrder"], support[draft]);
        Equal(["CancelOrder"], support[submitted]);
        var manager = Actions(db, withRoles).For(CommandShop.Order, [draft, submitted], CommandShop.As("mia", "Manager"));
        Equal(["delete"], manager[draft]);
        Equal(["ApproveOrder"], manager[submitted]);
    }

    public static void Empty_ids_and_soft_deleted_ids(CommandShop.Db db)
    {
        var model = CommandShop.Model(accessChecks: false);
        Assert.Empty(Actions(db, model).For(CommandShop.Product, [], Caller.Unrestricted));

        var id = CommandShop.NewProduct(db, "TV-1", "Draft");
        CommandShop.SoftDelete(db, CommandShop.Product, id);
        // Duplicate ids give one entry. Matching only matches live rows, so every conditioned action drops out; an
        // action without a condition (Product's delete) is listed for every id given (D8: callers pass live ids).
        var actions = Actions(db, model).For(CommandShop.Product, [id, id], Caller.Unrestricted);
        Assert.Equal([id], actions.Keys.ToArray());
        Equal(["delete"], actions[id]);
    }

    /// <summary>
    /// Parity (commands spec "Condition on a nullable text field", design parity hazards): <c>startsWith ok</c> folds
    /// ASCII case only and is false on null; <c>not(note = locked)</c> on a null note is false, so a null note counts
    /// as read-only (ADR-0002). Same data and expectations on SQLite and PostgreSQL.
    /// </summary>
    public static void Condition_on_a_nullable_text_field(CommandShop.Db db)
    {
        var model = CommandShop.Model();
        var ok1 = CommandShop.NewTicket(db, "a", "OK-1");
        var oslash = CommandShop.NewTicket(db, "b", "Øk");
        var none = CommandShop.NewTicket(db, "c", null);
        var locked = CommandShop.NewTicket(db, "d", "locked");

        var actions = Actions(db, model).For(CommandShop.Ticket, [ok1, oslash, none, locked], Caller.Unrestricted);

        Equal(["update", "delete", "ConfirmTicket"], actions[ok1]);
        Equal(["update", "delete"], actions[oslash]);
        Equal(["delete"], actions[none]);
        Equal(["delete"], actions[locked]);
        Assert.Equal([ok1], actions.Where(kv => kv.Value.Contains("ConfirmTicket")).Select(kv => kv.Key).ToArray());

        // The command engine gives the same answer on a single record.
        var service = new CommandService(db.Provider, model);
        Assert.True(service.Run(CommandShop.ConfirmTicket, ok1, default, Caller.Unrestricted).IsOk);
        Assert.Equal(CommandStatus.NotAvailable, service.Run(CommandShop.ConfirmTicket, oslash, default, Caller.Unrestricted).Status);
        var refused = service.Run(CommandShop.ConfirmTicket, none, default, Caller.Unrestricted);
        Assert.Equal(CommandStatus.NotAvailable, refused.Status);
        // Ticket has no state machine, so the message ends after the id.
        Assert.Equal($"Confirm ticket is not available for Ticket {none}.", Assert.Single(refused.Errors).Message);
    }
}
