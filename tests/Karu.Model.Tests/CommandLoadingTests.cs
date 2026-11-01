using Karu.Metamodel;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>Loading and building roles, state machines, commands and permissions (add-commands-and-state-machines
/// group 1). Exact locations are also pinned by each cmd-* fixture's expected.txt; these tests pin codes, positions,
/// wording and the built metamodel.</summary>
public class CommandLoadingTests
{
    const string AppFile = "features/catalogue/catalogue.app.yaml";

    static LoadedModel Load(string fixture) => ModelLoader.Load(Path.Combine(TestPaths.Fixtures, fixture));

    static AppModel Build(string fixture)
    {
        var build = MetamodelBuilder.Build(Path.Combine(TestPaths.Fixtures, fixture));
        Assert.Empty(build.Diagnostics);
        return build.Model!;
    }

    [Fact]
    public void Product_lifecycle_fixture_loads_with_no_diagnostics() =>
        Assert.Empty(Load("cmd-lifecycle").Diagnostics);

    [Fact]
    public void Several_sources_fixture_loads_with_no_diagnostics() =>
        Assert.Empty(Load("cmd-several-sources").Diagnostics);

    const string CommandKeys = "Allowed keys: on, kind, transition, field, availableWhen, input, sets";

    [Theory]
    [InlineData("cmd-schema-handler", 11, 5, Codes.UnknownKey, "unknown key 'handler'", CommandKeys)]
    [InlineData("cmd-schema-rules", 11, 5, Codes.UnknownKey, "unknown key 'rules'", CommandKeys)]
    [InlineData("cmd-schema-emits", 11, 5, Codes.UnknownKey, "unknown key 'emits'", CommandKeys)]
    [InlineData("cmd-schema-events", 7, 1, Codes.UnknownKey, "unknown key 'events' at the top level of the file",
        "Allowed keys: entities, queries, stateMachines, commands, permissions")]
    [InlineData("cmd-schema-sets-today", 10, 24, Codes.BadPattern, "'today' does not match the required pattern", "'sets' > 'decidedAt'")]
    [InlineData("cmd-schema-kind-archive", 10, 11, Codes.NotAllowedValue, "'archive' is not allowed as 'kind'", "Use one of: create, update, delete")]
    [InlineData("cmd-schema-permission-write", 8, 29, Codes.UnknownKey, "unknown key 'write'", "Allowed keys: read, create, update, delete")]
    public void Schema_errors_are_placed_at_the_offending_key_or_value(string fixture, int line, int col, string code, string start, string detail)
    {
        var d = Assert.Single(Load(fixture).Diagnostics);
        Assert.Equal((Severity.Error, AppFile, line, col, code), (d.Severity, d.File, d.Line, d.Col, d.Code));
        Assert.StartsWith(start, d.Message);
        Assert.Contains(detail, d.Message);
    }

    [Fact]
    public void Product_lifecycle_built()
    {
        var model = Build("cmd-lifecycle");
        var product = model.FindEntity("Catalogue.Product")!;
        var machine = Assert.Single(product.StateMachines);
        Assert.Equal("status", machine.Field);
        Assert.Equal([("Draft", "Active"), ("Active", "Discontinued")],
            machine.Moves.SelectMany(m => m.To.Select(t => (m.From, t))));
        Assert.True(machine.Allows("Draft", "Active"));
        Assert.False(machine.Allows("Discontinued", "Active"));

        var status = product.Field("status")!;
        Assert.True(status.ReadOnly);
        Assert.Equal("Draft", status.Default);
        Assert.True(product.IsStateField(status));
        Assert.False(product.Field("name")!.ReadOnly);
        Assert.Null(product.Field("name")!.Default);
        Assert.False(product.IsStateField(product.Field("name")!));
        Assert.Equal(new CondCompare("status", CondOp.Eq, "Discontinued"), product.ReadonlyWhen);

        var feature = Assert.Single(model.Features);
        Assert.Equal(["PublishProduct", "DiscontinueProduct"], feature.Commands.Select(c => c.Name));
        Assert.Equal(feature.Commands, model.Commands);
        var publish = model.FindCommand("catalogue", "PublishProduct")!;
        Assert.Same(feature.Commands[0], publish);
        Assert.Equal(("catalogue", "Catalogue.Product", "Catalogue.PublishProduct", CommandKind.Custom),
            (publish.Feature, publish.Entity, publish.QualifiedName, publish.Kind));
        Assert.Equal(("status", "Active"), (publish.Transition!.Field, publish.Transition.To));
        Assert.Equal(["Draft"], publish.Transition.From);
        Assert.Null(publish.AvailableWhen);
        Assert.Empty(publish.Input);
        Assert.Empty(publish.Sets);
        Assert.Equal(new Label("catalogue.commands.PublishProduct", "Publish product"), publish.Label);
        Assert.Null(model.FindCommand("catalogue", "PublishProdct"));
    }

    [Fact]
    public void Readonly_when_is_built_as_a_condition()
    {
        var product = Build("cmd-lifecycle").FindEntity("Catalogue.Product")!;
        Assert.Equal(new CondCompare("status", CondOp.Eq, "Discontinued"), product.ReadonlyWhen);
        Assert.Null(Build("cmd-lifecycle").FindEntity("Catalogue.Brand")!.ReadonlyWhen);
    }

    [Fact]
    public void Command_with_several_sources()
    {
        var model = Build("cmd-several-sources");
        var cancel = model.FindCommand("orders", "CancelOrder")!;
        Assert.Equal(("status", "Cancelled"), (cancel.Transition!.Field, cancel.Transition.To));
        Assert.Equal(["Draft", "Submitted"], cancel.Transition.From);

        var reason = Assert.Single(cancel.Input);
        Assert.Equal(("reason", FieldType.String, true, 200m, false), (reason.Name, reason.Type, reason.Required, reason.Max, reason.ReadOnly));
        Assert.Equal([new SetDef("decisionReason", SetToken.Input("reason")), new SetDef("decidedAt", SetToken.Now)], cancel.Sets);
        Assert.Equal(SetTokenKind.Input, cancel.Sets[0].Token.Kind);
        Assert.Equal("reason", cancel.Sets[0].Token.InputName);
        Assert.Empty(cancel.Roles);

        var submit = model.FindCommand("orders", "SubmitOrder")!;
        Assert.Equal(new CondCompare("note", CondOp.StartsWith, "ok"), submit.AvailableWhen);

        var delete = model.FindCommand("orders", "DeleteOrder")!;
        Assert.Equal((CommandKind.Delete, "Orders.Order"), (delete.Kind, delete.Entity));
        Assert.Null(delete.Transition);
        Assert.Equal(new CondCompare("status", CondOp.Eq, "Draft"), delete.AvailableWhen);
        var order = model.FindEntity("Orders.Order")!;
        Assert.Same(delete, Access.ExplicitCommand(model, order, CommandKind.Delete));
        Assert.Null(Access.ExplicitCommand(model, order, CommandKind.Update));

        // Without roles, access checks are off and permissions are empty.
        Assert.Empty(model.Roles);
        Assert.False(model.AccessChecks);
        Assert.Same(EntityPermissions.None, order.Permissions);
    }

    [Fact]
    public void Brand_permissions()
    {
        var model = Build("cmd-lifecycle");
        var brand = model.FindEntity("Catalogue.Brand")!.Permissions;
        Assert.Equal(["Sales", "Manager"], brand.Read);
        Assert.Equal(["Manager"], brand.Create);
        Assert.Equal(["Manager"], brand.Update);
        Assert.Empty(brand.Delete);
        Assert.Equal(["Admin"], model.FindEntity("Catalogue.Product")!.Permissions.Delete);
        Assert.Equal(["Manager"], model.FindCommand("catalogue", "PublishProduct")!.Roles);
        Assert.Equal(["Manager"], model.FindCommand("catalogue", "DiscontinueProduct")!.Roles);
    }

    [Fact]
    public void Pilot_roles()
    {
        var model = Build("cmd-lifecycle");
        Assert.Equal(["Sales", "Warehouse", "Support", "Manager", "Finance", "Admin"], model.Roles);
        Assert.True(model.AccessChecks);
    }

    [Fact]
    public void Models_without_the_new_keys_build_as_before()
    {
        var model = Build("valid");
        Assert.Empty(model.Roles);
        Assert.Empty(model.Commands);
        Assert.All(model.Entities, e =>
        {
            Assert.Empty(e.StateMachines);
            Assert.Null(e.ReadonlyWhen);
            Assert.Same(EntityPermissions.None, e.Permissions);
            Assert.All(e.DeclaredFields, f => Assert.Null(f.Default));
        });
    }
}
