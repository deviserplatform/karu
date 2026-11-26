using Karu.Metamodel;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>add-collection-commands group 1: a collection <c>key</c> (KARU337), a command's <c>collection</c> block
/// (KARU338) and the input derived from the child entity (design D2 to D4).</summary>
public sealed class CollectionCommandTests
{
    const string Catalogue = """
        entities:
          Product:
            fields:
              name: string
        """;

    const string Sales = """
        entities:
          Cart:
            aggregate: true
            fields:
              note: string?
              touchedAt: datetime?
            children:
              lines: { entity: CartLine, key: product }
          CartLine:
            fields:
              product: Catalogue.Product
              quantity: { type: int, min: 1, max: 1000000, required: true }
              price: decimal?
              comment: string?
        contracts:
          EditLines:
            kind: commandHandler
            input: Cart
        commands:
          AddItem:
            on: Cart
            collection: { name: lines, action: add, merge: { quantity: sum } }
          ChangeItem:
            on: Cart
            collection: { name: lines, action: change }
          RemoveItem:
            on: Cart
            collection: { name: lines, action: remove }
        """;

    static Dictionary<string, string> Features(string sales) => new() { ["catalogue"] = Catalogue, ["sales"] = sales };

    static List<Diagnostic> Errors(string sales) =>
        FieldTypeTests.WithModel(Features(sales), root => ModelLoader.Load(root).Diagnostics.Where(d => d.Severity == Severity.Error).ToList());

    static AppModel Build(string sales) => FieldTypeTests.WithModel(Features(sales), root =>
    {
        var result = MetamodelBuilder.Build(root);
        Assert.True(result.Model != null, string.Join("\n", result.Diagnostics));
        return result.Model!;
    });

    /// <summary>The one error, with <paramref name="code"/>, on the first line of <paramref name="sales"/> that contains
    /// <paramref name="marker"/>.</summary>
    static string Single(string sales, string code, string marker)
    {
        var errors = Errors(sales);
        var d = Assert.Single(errors);
        Assert.Equal(code, d.Code);
        var line = sales.Split('\n').ToList().FindIndex(l => l.Contains(marker, StringComparison.Ordinal)) + 1;
        Assert.True(line > 0, $"marker '{marker}' not found");
        Assert.Equal(line, d.Line);
        return d.Message;
    }

    static CommandDef Command(AppModel model, string name) => model.Commands.Single(c => c.Name == name);

    [Fact]
    public void Cart_lines_keyed_by_product()
    {
        Assert.Empty(Errors(Sales));
        var model = Build(Sales);
        Assert.Equal("product", model.FindEntity("Sales.Cart")!.Children.Single().Key);
    }

    [Fact]
    public void Add_takes_the_key_then_the_other_writable_fields()
    {
        var add = Command(Build(Sales), "AddItem");
        Assert.Equal(CommandKind.Custom, add.Kind);
        Assert.Null(add.Handler);
        Assert.Equal(new CollectionActionDef("lines", CollectionAction.Add, "product", ["quantity", "price", "comment"], ["quantity"]).ToString(),
            add.Collection!.ToString());
        Assert.Equal(["product", "quantity", "price", "comment"], add.Input.Select(f => f.Name));
        var product = add.Input[0];
        Assert.Equal((FieldType.Ref, true, "Catalogue.Product"), (product.Type, product.Required, product.Target?.QualifiedName));
        var quantity = add.Input[1];
        Assert.Equal((FieldType.Int, true, 1m, 1000000m), (quantity.Type, quantity.Required, quantity.Min, quantity.Max));
        Assert.False(add.Input[2].Required);
        // The inputs carry the child fields' labels.
        Assert.Equal(Label.ForField("sales", "CartLine", "quantity"), quantity.Label);
    }

    [Fact]
    public void Change_takes_an_optional_new_key()
    {
        var change = Command(Build(Sales), "ChangeItem");
        Assert.Equal(["product", "quantity", "price", "comment", "newProduct"], change.Input.Select(f => f.Name));
        var newProduct = change.Input[^1];
        Assert.Equal((FieldType.Ref, false, "Catalogue.Product"), (newProduct.Type, newProduct.Required, newProduct.Target?.QualifiedName));
        Assert.Equal("New product", newProduct.Label.Text);
        Assert.Equal("newProduct", change.Collection!.NewKeyInput);
    }

    [Fact]
    public void Remove_takes_the_key_only() =>
        Assert.Equal(["product"], Command(Build(Sales), "RemoveItem").Input.Select(f => f.Name));

    [Fact]
    public void Fields_limit_the_input_in_child_order()
    {
        var sales = Sales.Replace("collection: { name: lines, action: change }",
            "handler: EditLines\n    collection: { name: lines, action: change, fields: [comment, quantity] }");
        Assert.Empty(Errors(sales));
        Assert.Equal(["product", "quantity", "comment", "newProduct"], Command(Build(sales), "ChangeItem").Input.Select(f => f.Name));
    }

    // ---- KARU337 ----

    [Fact]
    public void A_decimal_key_is_KARU337() =>
        Assert.EndsWith("but 'price' is a decimal field; a key is a ref, string, int, enum or date field",
            Single(Sales.Replace("key: product", "key: price"), Codes.CollectionKey, "key: price"));

    [Fact]
    public void An_optional_key_is_KARU337() =>
        Assert.Contains("but 'comment' is optional; make it required",
            Single(Sales.Replace("key: product", "key: comment"), Codes.CollectionKey, "key: comment"));

    [Fact]
    public void An_unknown_key_is_KARU337_with_a_suggestion() =>
        Assert.EndsWith("but 'CartLine' has no field 'prodct'; did you mean 'product'?",
            Single(Sales.Replace("key: product", "key: prodct"), Codes.CollectionKey, "key: prodct"));

    // ---- KARU338 ----

    [Fact]
    public void A_collection_without_a_key_is_KARU338()
    {
        var errors = Errors(Sales.Replace("lines: { entity: CartLine, key: product }", "lines: CartLine"));
        Assert.Equal(3, errors.Count);
        Assert.All(errors, d => Assert.Equal(Codes.CollectionCommand, d.Code));
        Assert.Contains("but the collection must declare a key to find it", errors[0].Message);
    }

    [Fact]
    public void An_unknown_collection_is_KARU338_with_a_suggestion() =>
        Assert.EndsWith("but 'Cart' has no such collection; did you mean 'lines'?",
            Single(Sales.Replace("{ name: lines, action: remove }", "{ name: lnes, action: remove }"), Codes.CollectionCommand, "name: lnes"));

    [Fact]
    public void Declared_input_on_a_collection_command_is_KARU338() =>
        Assert.EndsWith("takes its input from 'CartLine'; remove 'input'",
            Single(Sales.Replace("collection: { name: lines, action: remove }", "collection: { name: lines, action: remove }\n    input: { note: string }"),
                Codes.CollectionCommand, "input: { note: string }"));

    [Theory]
    [InlineData("sets: { touchedAt: $now }", "sets")]
    [InlineData("idempotent: product", "idempotent")]
    public void Sets_or_idempotent_beside_a_collection_is_KARU338(string extra, string key) =>
        Assert.Contains($"so it cannot also declare '{key}'",
            Single(Sales.Replace("collection: { name: lines, action: remove }", "collection: { name: lines, action: remove }\n    " + extra),
                Codes.CollectionCommand, extra));

    [Fact]
    public void A_kind_command_cannot_edit_a_collection_item() =>
        Assert.Contains("a standard command cannot edit a collection item",
            Single(Sales.Replace("    collection: { name: lines, action: remove }", "    kind: update\n    collection: { name: lines, action: remove }"),
                Codes.CollectionCommand, "action: remove"));

    [Fact]
    public void Merge_on_remove_is_KARU338() =>
        Assert.Contains("only add and change merge",
            Single(Sales.Replace("{ name: lines, action: remove }", "{ name: lines, action: remove, merge: { quantity: sum } }"),
                Codes.CollectionCommand, "action: remove"));

    [Fact]
    public void Merging_a_text_field_is_KARU338() =>
        Assert.Contains("'comment' is not an int or decimal field",
            Single(Sales.Replace("merge: { quantity: sum }", "merge: { comment: sum }"), Codes.CollectionCommand, "merge: { comment"));

    [Fact]
    public void Merging_a_field_the_command_does_not_take_is_KARU338() =>
        Assert.Contains("'price' is not among the command's fields",
            Single(Sales.Replace("merge: { quantity: sum }", "merge: { price: sum }, fields: [quantity]"), Codes.CollectionCommand, "merge: { price"));

    [Fact]
    public void Fields_on_remove_is_KARU338() =>
        Assert.Contains("which needs the key only; remove 'fields'",
            Single(Sales.Replace("{ name: lines, action: remove }", "{ name: lines, action: remove, fields: [comment] }"),
                Codes.CollectionCommand, "action: remove"));

    [Fact]
    public void The_key_in_fields_is_KARU338() =>
        Assert.Contains("which the command always takes; remove it from 'fields'",
            Single(Sales.Replace("{ name: lines, action: change }", "{ name: lines, action: change, fields: [product, quantity] }"),
                Codes.CollectionCommand, "action: change"));

    [Fact]
    public void Fields_that_leave_a_required_field_unfilled_are_KARU338() =>
        Assert.EndsWith("'quantity' of 'CartLine' is required, and command 'ChangeItem' neither takes it nor has a handler to fill it; add it to 'fields', or add a handler",
            Single(Sales.Replace("{ name: lines, action: change }", "{ name: lines, action: change, fields: [comment] }"),
                Codes.CollectionCommand, "action: change"));

    [Fact]
    public void A_handler_may_fill_the_fields_left_out() =>
        Assert.Empty(Errors(Sales.Replace("collection: { name: lines, action: change }",
            "handler: EditLines\n    collection: { name: lines, action: change, fields: [comment] }")));

    [Fact]
    public void A_child_field_named_like_the_new_key_input_is_KARU338() =>
        Assert.Contains("but 'CartLine' has a field 'newProduct'; rename that field",
            Single(Sales.Replace("comment: string?", "newProduct: string?"), Codes.CollectionCommand, "action: change"));
}
