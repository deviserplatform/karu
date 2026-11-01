namespace Karu.Metamodel.Tests;

/// <summary><see cref="ActionConditions"/>: the availability condition of each record action (design D8).</summary>
public class ActionConditionsTests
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

    static CommandDef Kind(CommandKind kind, ConditionDef? availableWhen = null) =>
        new($"{kind}Order", "orders", "Orders.Order", kind, null, availableWhen, [], [], []);

    static AppModel Model(EntityDef order, IReadOnlyList<CommandDef> commands, IReadOnlyList<string>? roles = null) =>
        new AppModel("shop", "Shop", [new FeatureDef("orders", "Orders", [order]) { Commands = commands }],
            new DataSourceDef("default", "sqlite", "data/app.db", null)) { Roles = roles ?? [] };

    static Caller With(params string[] roles) => new("someone", roles.ToHashSet());

    static readonly ConditionDef Discontinued = new CondCompare("status", CondOp.Eq, "Cancelled");
    static readonly ConditionDef HasNote = new CondNot(new CondCompare("number", CondOp.IsNull, null));

    [Fact]
    public void Update_is_not_readonly_when_and_the_explicit_update_available_when()
    {
        var order = Order(readonlyWhen: Discontinued);
        Assert.Equal(new CondNot(Discontinued), ActionConditions.Update(Model(order, []), order));

        var both = ActionConditions.Update(Model(order, [Kind(CommandKind.Update, HasNote)]), order);
        var all = Assert.IsType<CondAll>(both);
        Assert.Equal([new CondNot(Discontinued), HasNote], all.Items);

        var plain = Order();
        Assert.Equal(HasNote, ActionConditions.Update(Model(plain, [Kind(CommandKind.Update, HasNote)]), plain));
    }

    [Fact]
    public void Delete_is_the_explicit_delete_available_when_only()
    {
        var order = Order(readonlyWhen: Discontinued);
        Assert.Null(ActionConditions.Delete(Model(order, []), order));
        Assert.Equal(HasNote, ActionConditions.Delete(Model(order, [Kind(CommandKind.Delete, HasNote)]), order));
    }

    [Fact]
    public void A_command_is_state_in_from_and_its_available_when()
    {
        var only = Assert.IsType<CondCompare>(ActionConditions.Command(Cancel()));
        Assert.Equal(("status", CondOp.In), (only.Path, only.Op));
        Assert.Equal(["Draft", "Submitted"], Assert.IsAssignableFrom<IReadOnlyList<object>>(only.Value).Cast<string>());

        var all = Assert.IsType<CondAll>(ActionConditions.Command(Cancel(availableWhen: HasNote)));
        Assert.Equal(2, all.Items.Count);
        var state = Assert.IsType<CondCompare>(all.Items[0]);
        Assert.Equal(("status", CondOp.In), (state.Path, state.Op));
        Assert.Equal(HasNote, all.Items[1]);

        var sets = new CommandDef("StampOrder", "orders", "Orders.Order", CommandKind.Custom, null, HasNote, [],
            [new SetDef("number", SetToken.User)], []);
        Assert.Equal(HasNote, ActionConditions.Command(sets));
    }

    [Fact]
    public void No_condition_gives_null()
    {
        var order = Order();
        var model = Model(order, [Kind(CommandKind.Update), Kind(CommandKind.Delete)]);
        Assert.Null(ActionConditions.Update(model, order));
        Assert.Null(ActionConditions.Delete(model, order));
        Assert.Null(ActionConditions.Command(new CommandDef("StampOrder", "orders", "Orders.Order", CommandKind.Custom, null, null, [],
            [new SetDef("number", SetToken.User)], [])));
        Assert.Null(ActionConditions.Command(Kind(CommandKind.Delete)));
    }
}
