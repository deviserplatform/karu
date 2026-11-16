namespace Karu.Metamodel.Tests;

/// <summary><see cref="Access"/> and <see cref="Caller"/> on code-built models (design D1, D4).</summary>
public class AccessTests
{
    static FieldDef Status() =>
        new("status", FieldType.Enum, "status", Label.ForField("orders", "Order", "status"),
            enumValues: ["Draft", "Submitted", "Cancelled"], readOnly: true, defaultValue: "Draft");

    static FieldDef Number() => new("number", FieldType.String, "number", Label.ForField("orders", "Order", "number"));

    static readonly StateMachineDef Lifecycle = new("status",
        [new StateMoves("Draft", ["Submitted", "Cancelled"]), new StateMoves("Submitted", ["Cancelled"])]);

    static EntityDef Order(EntityPermissions? permissions = null, ConditionDef? readonlyWhen = null) =>
        new EntityDef("orders", "Order", [Number(), Status()])
        {
            StateMachines = [Lifecycle],
            Permissions = permissions ?? EntityPermissions.None,
            ReadonlyWhen = readonlyWhen,
        };

    static CommandDef Cancel(IReadOnlyList<string>? roles = null, ConditionDef? availableWhen = null) =>
        new("CancelOrder", "orders", "Orders.Order", CommandKind.Custom,
            new TransitionDef("status", ["Draft", "Submitted"], "Cancelled"), availableWhen, [], [], roles ?? []);

    static CommandDef SystemCommand() => new("SystemFinish", "orders", "Orders.Order", CommandKind.Custom,
        new TransitionDef("status", ["Draft"], "Submitted"), null, [], [], ["System"]);

    static CommandDef Kind(CommandKind kind, ConditionDef? availableWhen = null) =>
        new($"{kind}Order", "orders", "Orders.Order", kind, null, availableWhen, [], [], []);

    static AppModel Model(EntityDef order, IReadOnlyList<CommandDef> commands, IReadOnlyList<string>? roles = null) =>
        new AppModel("shop", "Shop", [new FeatureDef("orders", "Orders", [order]) { Commands = commands }],
            new DataSourceDef("default", "sqlite", "data/app.db", null)) { Roles = roles ?? [] };

    static Caller With(params string[] roles) => new("someone", roles.ToHashSet());

    static readonly string[] AllRoles = ["Sales", "Manager", "Admin"];

    [Fact]
    public void Missing_entries_and_lists_deny_by_default()
    {
        var order = Order(new EntityPermissions(["Sales", "Manager"], ["Manager"], ["Manager"], []));
        var model = Model(order, [Cancel()], AllRoles);
        var everyone = With(AllRoles);
        Assert.True(model.AccessChecks);
        Assert.True(Access.Allows(model, order, StandardAction.Read, With("Sales")));
        Assert.False(Access.Allows(model, order, StandardAction.Create, With("Sales")));
        Assert.True(Access.Allows(model, order, StandardAction.Update, With("Sales", "Manager")));
        Assert.False(Access.Allows(model, order, StandardAction.Delete, everyone));    // empty list
        Assert.False(Access.Allows(model, model.FindCommand("orders", "CancelOrder")!, everyone)); // no entry

        var noEntry = Order();
        var bare = Model(noEntry, [], AllRoles);
        foreach (var action in Enum.GetValues<StandardAction>())
            Assert.False(Access.Allows(bare, noEntry, action, everyone));
        Assert.False(Access.Allows(model, order, StandardAction.Read, With()));
    }

    [Fact]
    public void System_custom_command_is_never_allowed_to_external_callers()
    {
        var order = Order();
        var command = SystemCommand();
        var model = Model(order, [command], AllRoles);
        Assert.False(Access.Allows(model, command, Caller.Unrestricted));
        Assert.False(Access.Allows(model, command, With("Admin", "System")));
        Assert.False(Access.Allows(Model(order, [command]), command, Caller.Unrestricted));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Resolved_System_permission_is_denied_before_all_external_bypasses(bool accessChecks)
    {
        // The builder removes the reserved token from Roles and sets the distinct flag.
        var command = Cancel() with { SystemOnly = true };
        var model = Model(Order(), [command], accessChecks ? AllRoles : []);
        Assert.Empty(command.Roles);
        foreach (var caller in new[] { Caller.Unrestricted, With("Admin"), With("System"),
                     new Caller("System", new HashSet<string> { "Admin", "System" }), With() })
            Assert.False(Access.Allows(model, command, caller));
    }

    [Fact]
    public void A_custom_command_uses_its_own_list()
    {
        var order = Order(new EntityPermissions(["Sales"], [], ["Sales"], []));
        var model = Model(order, [Cancel(["Manager"])], AllRoles);
        var cancel = model.FindCommand("orders", "CancelOrder")!;
        Assert.True(Access.Allows(model, cancel, With("Manager")));
        Assert.False(Access.Allows(model, cancel, With("Sales")));
    }

    [Fact]
    public void Unrestricted_caller_is_allowed_everything_even_with_roles()
    {
        var order = Order();
        var model = Model(order, [Cancel()], AllRoles);
        var caller = Caller.Unrestricted;
        Assert.True(caller.IsUnrestricted);
        Assert.Null(caller.Name);
        Assert.Empty(caller.Roles);
        foreach (var action in Enum.GetValues<StandardAction>())
            Assert.True(Access.Allows(model, order, action, caller));
        Assert.True(Access.Allows(model, model.Commands.Single(), caller));
        Assert.False(With(AllRoles).IsUnrestricted);
        Assert.NotEqual(Caller.Unrestricted, new Caller(null, new HashSet<string>()));
    }

    [Fact]
    public void Access_checks_are_off_without_roles()
    {
        var order = Order();
        var model = Model(order, [Cancel(), Kind(CommandKind.Delete)]);
        Assert.False(model.AccessChecks);
        foreach (var action in Enum.GetValues<StandardAction>())
            Assert.True(Access.Allows(model, order, action, With()));
        Assert.All(model.Commands, c => Assert.True(Access.Allows(model, c, With())));
    }

    [Fact]
    public void A_kind_delete_command_uses_the_entity_delete_list()
    {
        var order = Order(new EntityPermissions(["Sales", "Admin"], ["Sales"], ["Sales"], ["Admin"]));
        var delete = Kind(CommandKind.Delete);
        var model = Model(order, [delete], AllRoles);
        Assert.True(Access.Allows(model, delete, With("Admin")));
        Assert.False(Access.Allows(model, delete, With("Sales")));
        Assert.Same(delete, Access.ExplicitCommand(model, order, CommandKind.Delete));
        Assert.Null(Access.ExplicitCommand(model, order, CommandKind.Update));
        Assert.Throws<ArgumentException>(() => Access.ExplicitCommand(model, order, CommandKind.Custom));
        Assert.Equal(StandardAction.Delete, Access.ActionOf(CommandKind.Delete));
    }

    [Fact]
    public void Entity_permissions_list_per_action()
    {
        var p = new EntityPermissions(["R"], ["C"], ["U"], ["D"]);
        Assert.Equal(["R", "C", "U", "D"], Enum.GetValues<StandardAction>().Select(a => p.For(a).Single()));
        Assert.All(Enum.GetValues<StandardAction>(), a => Assert.Empty(EntityPermissions.None.For(a)));
    }

    [Fact]
    public void Model_defaults_and_command_lookup()
    {
        var order = new EntityDef("orders", "Order", [Number()]);
        Assert.Empty(order.StateMachines);
        Assert.Null(order.ReadonlyWhen);
        Assert.Same(EntityPermissions.None, order.Permissions);
        var model = new AppModel("shop", "Shop", [new FeatureDef("orders", "Orders", [order])],
            new DataSourceDef("default", "sqlite", "data/app.db", null));
        Assert.Empty(model.Roles);
        Assert.Empty(model.Commands);
        Assert.Null(model.FindCommand("orders", "CancelOrder"));
    }

    [Fact]
    public void Invariants_reject_inconsistent_definitions()
    {
        // A state machine needs a declared enum field.
        Assert.Throws<ArgumentException>(() => new EntityDef("orders", "Order", [Number()]) { StateMachines = [new StateMachineDef("number", [])] });
        Assert.Throws<ArgumentException>(() => new EntityDef("orders", "Order", [Number()]) { StateMachines = [Lifecycle] });
        // A default is one of the values of an enum field.
        Assert.Throws<ArgumentException>(() => new FieldDef("status", FieldType.Enum, "status", new Label("k", "Status"),
            enumValues: ["Draft"], defaultValue: "Live"));
        Assert.Throws<ArgumentException>(() => new FieldDef("months", FieldType.Int, "months", new Label("k", "Months"), defaultValue: "12"));
        // Command shapes.
        Assert.Throws<ArgumentException>(() => new CommandDef("Touch", "orders", "Orders.Order", CommandKind.Custom, null, null, [], [], []));
        Assert.Throws<ArgumentException>(() => new CommandDef("X", "orders", "Order", CommandKind.Delete, null, null, [], [], []));
        Assert.Throws<ArgumentException>(() => new CommandDef("X", "orders", "Orders.Order", CommandKind.Update,
            new TransitionDef("status", ["Draft"], "Cancelled"), null, [], [], []));
        Assert.Throws<ArgumentException>(() => new CommandDef("X", "orders", "Orders.Order", CommandKind.Delete, null, null, [], [], ["Admin"]));
        Assert.Throws<ArgumentException>(() => new CommandDef("X", "orders", "Orders.Order", CommandKind.Create, null,
            new CondCompare("status", CondOp.Eq, "Draft"), [], [], []));
    }

    [Theory]
    [InlineData("$now", SetTokenKind.Now, null)]
    [InlineData("$user", SetTokenKind.User, null)]
    [InlineData("$input.reason", SetTokenKind.Input, "reason")]
    public void Set_tokens_parse_and_print(string text, SetTokenKind kind, string? input)
    {
        var token = SetToken.TryParse(text)!;
        Assert.Equal((kind, input), (token.Kind, token.InputName));
        Assert.Equal(text, token.ToString());
    }

    [Theory]
    [InlineData("$today")]
    [InlineData("today")]
    [InlineData("$input.")]
    [InlineData("$input.a.b")]
    [InlineData("$NOW")]
    public void Unknown_set_tokens_do_not_parse(string text) => Assert.Null(SetToken.TryParse(text));

    // ---- sql queries (add-sql-queries design D3) ----

    static SqlQueryDef Report(params string[] roles) =>
        new("BrandSummary", "orders", "BrandSummary", [],
            [new("number", Number())], ["Orders.Order"], true, SqlQueryDef.DefaultMaxRows, roles,
            new Dictionary<string, SqlFileDef> { ["sqlite"] = new("features/orders/BrandSummary.sqlite.sql", "select 1") });

    [Fact]
    public void A_sql_query_is_allowed_for_a_caller_with_one_of_its_roles()
    {
        var model = Model(Order(), [], AllRoles);
        var query = Report("Manager", "Admin");
        Assert.True(Access.Allows(model, query, With("Manager")));
        Assert.True(Access.Allows(model, query, With("Sales", "Admin")));
    }

    [Fact]
    public void A_sql_query_is_denied_for_a_caller_without_its_roles_and_for_an_empty_role_list()
    {
        var model = Model(Order(), [], AllRoles);
        Assert.False(Access.Allows(model, Report("Manager"), With("Sales")));
        Assert.False(Access.Allows(model, Report("Manager"), With()));
        Assert.False(Access.Allows(model, Report(), With(AllRoles)));
    }

    [Fact]
    public void A_sql_query_is_open_to_the_unrestricted_caller_and_when_checks_are_off()
    {
        Assert.True(Access.Allows(Model(Order(), [], AllRoles), Report("Manager"), Caller.Unrestricted));
        var noRoles = Model(Order(), []);
        Assert.False(noRoles.AccessChecks);
        Assert.True(Access.Allows(noRoles, Report("Manager"), With("Sales")));
        Assert.True(Access.Allows(noRoles, Report(), With()));
    }

    [Fact]
    public void System_is_not_a_bypass_for_a_sql_query()
    {
        Assert.False(Access.Allows(Model(Order(), [], AllRoles), Report("Manager"), With("System")));
    }
}
