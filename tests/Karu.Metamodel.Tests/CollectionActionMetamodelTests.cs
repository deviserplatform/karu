using Karu.Metamodel;

namespace Karu.Metamodel.Tests;

/// <summary>Collection actions on code-built defs (add-collection-commands design D1, D3 and D4).</summary>
public class CollectionActionMetamodelTests
{
    static FieldDef Field(string name, FieldType type, bool required = true) =>
        new(name, type, Naming.Column(name), Label.ForField("sales", "CartLine", name), required: required);

    static CommandDef Command(CollectionActionDef action, IReadOnlyList<FieldDef> input, CommandKind kind = CommandKind.Custom,
        IReadOnlyList<SetDef>? sets = null) =>
        new("ChangeItem", "sales", "Sales.Cart", kind, null, null, input, sets ?? [], [], collection: action);

    static readonly CollectionActionDef Change = new("lines", CollectionAction.Change, "code", ["quantity"], ["quantity"]);

    static readonly FieldDef[] ChangeInput = [Field("code", FieldType.String), Field("quantity", FieldType.Int), Field("newCode", FieldType.String, false)];

    [Fact]
    public void A_custom_command_with_only_a_collection_action_is_accepted()
    {
        var command = Command(Change, ChangeInput);
        Assert.Same(Change, command.Collection);
        Assert.Null(command.Handler);
        Assert.Equal("newCode", command.Collection!.NewKeyInput);
    }

    [Fact]
    public void The_input_must_be_the_derived_input() =>
        Assert.Contains("must be code, quantity, newCode", Assert.Throws<ArgumentException>(() => Command(Change, ChangeInput[..2])).Message);

    [Fact]
    public void A_kind_command_cannot_have_a_collection_action() =>
        Assert.Throws<ArgumentException>(() => Command(Change, [], CommandKind.Update));

    [Fact]
    public void Sets_beside_a_collection_action_throw() =>
        Assert.Throws<ArgumentException>(() => Command(Change, ChangeInput, sets: [new SetDef("note", SetToken.Now)]));

    [Fact]
    public void A_collection_command_cannot_be_idempotent() =>
        Assert.Throws<ArgumentException>(() => Command(Change, ChangeInput) with { Idempotent = "code" });

    [Theory]
    [InlineData(CollectionAction.Remove, new[] { "quantity" }, new string[0])]
    [InlineData(CollectionAction.Remove, new string[0], new[] { "quantity" })]
    [InlineData(CollectionAction.Add, new[] { "code" }, new string[0])]
    [InlineData(CollectionAction.Add, new[] { "quantity" }, new[] { "price" })]
    public void An_inconsistent_action_throws(CollectionAction action, string[] fields, string[] merge) =>
        Assert.Throws<ArgumentException>(() => new CollectionActionDef("lines", action, "code", fields, merge));

    [Fact]
    public void Only_change_has_a_new_key_input()
    {
        Assert.Null(new CollectionActionDef("lines", CollectionAction.Add, "product", [], []).NewKeyInput);
        Assert.Equal("newProduct", new CollectionActionDef("lines", CollectionAction.Change, "product", [], []).NewKeyInput);
    }
}
