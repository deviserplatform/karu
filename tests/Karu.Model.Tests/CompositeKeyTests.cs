using Karu.Metamodel;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>add-composite-keys task group 1 (composite-keys, entity-references, aggregates, storage-mapping and metamodel
/// specs): the <c>key:</c> declaration, its part-type rules, the refusals and the mapped storage entry. Models are written to
/// a temp folder and loaded through the real loader.</summary>
public sealed class CompositeKeyTests
{
    const string OrderAndLine = """
        entities:
          Order:
            fields:
              number: { type: string, max: 20 }
          OrderLine:
            key: [order, product]
            fields:
              order: { ref: Order, required: true }
              product: { type: int, required: true }
              quantity: { type: int }
        """;

    static EntityDef Line(AppModel model) => model.FindEntity("Shop.OrderLine")!;

    static Diagnostic Single342(string app, string? storage = null) =>
        Assert.Single(EntityIdTests.Errors(app, storage), d => d.Code == Codes.CompositeKeyDeclaration);

    [Fact]
    public void Order_line_keyed_by_a_reference_and_an_int_loads_with_two_parts()
    {
        var line = Line(EntityIdTests.BuildOk(OrderAndLine));
        Assert.Equal(["order", "product"], line.Key.Parts.Select(p => p.Name));
        Assert.Equal([KeyType.Int, KeyType.Int], line.Key.PartTypes);
        Assert.True(line.Key.Assigned);
        Assert.Equal(KeyGeneration.None, line.Key.Generation);
        Assert.DoesNotContain(line.Fields, f => f.Name == "id");
        Assert.Equal(["deletedAt", "order", "product", "quantity"], line.Fields.Select(f => f.Name));
        Assert.Throws<InvalidOperationException>(() => line.Id);
    }

    [Fact]
    public void A_string_part_with_max_and_a_uuid_reference_part_are_allowed()
    {
        var model = EntityIdTests.BuildOk("""
            entities:
              Shipper:
                id: uuid
                fields:
                  name: { type: string, max: 40 }
              Parcel:
                key: [shipper, code]
                fields:
                  shipper: { ref: Shipper, required: true }
                  code: { type: string, max: 12, required: true }
            """);
        Assert.Equal([KeyType.Uuid, KeyType.String], model.FindEntity("Shop.Parcel")!.Key.PartTypes);
    }

    [Theory]
    [InlineData("date", "{ type: date, required: true }")]
    [InlineData("datetime", "{ type: datetime, required: true }")]
    [InlineData("decimal", "{ type: decimal, required: true }")]
    [InlineData("bool", "{ type: bool, required: true }")]
    [InlineData("enum", "{ type: enum, values: [A, B], required: true }")]
    public void An_unsupported_part_type_is_KARU342_at_the_part(string type, string field)
    {
        var error = Single342($"entities:\n  Entry:\n    key: [day, warehouse]\n    fields:\n      day: {field}\n      warehouse: {{ type: int, required: true }}\n");
        Assert.Equal((3, 11), (error.Line, error.Col));
        Assert.Contains($"key part 'day' has type {type}", error.Message);
        Assert.Contains("a key part is an int, a string with max, a uuid, or a reference to an entity with a single-part key", error.Message);
    }

    [Fact]
    public void Both_id_and_key_are_KARU342()
    {
        var error = Single342("entities:\n  Entry:\n    id: int\n    key: [a, b]\n    fields:\n      a: { type: int, required: true }\n      b: { type: int, required: true }\n");
        Assert.Contains("an entity declares either id or key, not both", error.Message);
    }

    [Theory]
    [InlineData("a: { type: int }", "must be required")]
    [InlineData("a: { type: string, required: true }", "a string key part needs max")]
    [InlineData("a: { value: Address, required: true }", "is a value field")]
    public void A_part_that_is_optional_has_no_max_or_is_a_value_field_is_KARU342(string field, string message)
    {
        var app = "entities:\n  Entry:\n    key: [a, b]\n    fields:\n      " + field + "\n      b: { type: int, required: true }\n";
        if (field.Contains("Address")) app = "valueObjects:\n  Address:\n    fields:\n      line: { type: string, max: 10 }\n" + app;
        Assert.Contains(message, Assert.Single(EntityIdTests.Errors(app), d => d.Code == Codes.CompositeKeyDeclaration).Message);
    }

    [Fact]
    public void A_part_that_is_not_a_field_is_KARU342()
    {
        var error = Single342("entities:\n  Entry:\n    key: [a, missing]\n    fields:\n      a: { type: int, required: true }\n");
        Assert.Contains("key part 'missing' is not a field of 'Entry'", error.Message);
    }

    [Fact]
    public void A_key_of_one_part_is_refused_by_the_schema()
    {
        var errors = EntityIdTests.Errors("entities:\n  Entry:\n    key: [a]\n    fields:\n      a: { type: int, required: true }\n");
        Assert.NotEmpty(errors);
        Assert.DoesNotContain(errors, d => d.Code == Codes.CompositeKeyDeclaration);
    }

    // ---- refusals ----------------------------------------------------------------------------------------------------

    [Fact]
    public void A_reference_to_a_composite_entity_is_refused_at_the_reference()
    {
        var error = Single342(OrderAndLine + "\n  Note:\n    fields:\n      line: { ref: OrderLine }\n");
        Assert.Equal("'OrderLine' has a composite key and cannot be referenced", error.Message);
    }

    [Fact]
    public void A_reference_to_a_single_key_entity_still_works()
    {
        EntityIdTests.BuildOk(OrderAndLine);
    }

    [Fact]
    public void A_query_from_and_a_command_on_a_composite_entity_are_refused()
    {
        var errors = EntityIdTests.Errors(OrderAndLine + "\nqueries:\n  AllLines:\n    from: OrderLine\n    select: [quantity]\ncommands:\n  Bump:\n    on: OrderLine\n    sets: { quantity: $input.q }\n    input: { q: { type: int } }\n");
        Assert.Equal(["'OrderLine' has a composite key and cannot be the from of a query", "'OrderLine' has a composite key and cannot be the target of a command"],
            errors.Where(d => d.Code == Codes.CompositeKeyDeclaration).Select(d => d.Message).Order());
    }

    [Fact]
    public void An_approval_on_a_composite_entity_is_refused()
    {
        using var f = new ApprovalFixture("""
            entities:
              Order:
                fields:
                  number: { type: string, max: 20 }
              OrderLine:
                key: [order, product]
                fields:
                  order: { ref: Order, required: true }
                  product: { type: int, required: true }
                  status: { type: enum, values: [Draft, Active], default: Draft }
            stateMachines:
              OrderLine.status: { }
            commands:
              Publish: { on: Order, sets: { number: $input.note }, input: { note: { type: string } } }
              Reject: { on: Order, sets: { number: $input.reason }, input: { reason: { type: string } } }
            permissions:
              Publish: [System]
              Reject: [System]
            approvals:
              LineApproval:
                on: OrderLine
                trigger: { enters: Draft }
                steps:
                  - name: Review
                    approvers: { role: Manager }
                    rule: any
                onApproved: Publish
                onRejected: Reject
            """);
        var error = Assert.Single(f.Build().Diagnostics, d => d.Code == Codes.CompositeKeyDeclaration);
        Assert.Equal("'OrderLine' has a composite key and approval rules are refused on a composite-keyed entity", error.Message);
    }

    [Fact]
    public void A_composite_entity_with_children_is_refused_at_children()
    {
        var error = Single342("""
            entities:
              OrderLine:
                aggregate: true
                key: [order, product]
                children: { notes: OrderLineNote }
                fields:
                  order: { type: int, required: true }
                  product: { type: int, required: true }
              OrderLineNote:
                fields:
                  text: { type: string, max: 20 }
            """);
        Assert.Equal((5, 5), (error.Line, error.Col));
        Assert.Contains("a composite-keyed entity cannot own children", error.Message);
    }

    [Fact]
    public void A_composite_entity_may_be_a_child_of_a_single_key_root_and_its_reference_is_the_owner()
    {
        var model = EntityIdTests.BuildOk("""
            entities:
              Order:
                aggregate: true
                children: { lines: OrderLine }
                fields:
                  number: { type: string, max: 20 }
              OrderLine:
                key: [order, product]
                fields:
                  order: { ref: Order, required: true }
                  product: { type: int, required: true }
                  quantity: { type: int }
            """);
        var line = Line(model);
        Assert.True(line.IsChild);
        Assert.Equal("order", line.OwnerField!.Name);
        Assert.Same(line.Key.Parts[0], line.OwnerField);
        Assert.Equal(1, line.Fields.Count(f => f.Name == "order"));
        Assert.Equal(["deletedAt", "order", "product", "quantity"], line.Fields.Select(f => f.Name));
    }

    // ---- storage -----------------------------------------------------------------------------------------------------

    const string MappedApp = """
        entities:
          Order:
            fields:
              number: { type: string, max: 20 }
          OrderLine:
            key: [order, product]
            fields:
              order: { ref: Order, required: true }
              product: { type: int, required: true }
              quantity: { type: int }
        """;

    static string Storage(string idEntry) => $$"""
        dialect: sqlite
        entities:
          Order:
            mode: mapped
            table: Orders
            id: { column: OrderID }
            columns:
              number: Number
          OrderLine:
            mode: mapped
            table: OrderDetails
        {{idEntry}}    columns:
              order: OrderID
              product: ProductID
              quantity: Quantity
        """;

    [Fact]
    public void A_mapped_composite_entity_takes_its_key_columns_from_columns()
    {
        var model = EntityIdTests.BuildOk(MappedApp, Storage(""));
        var line = Line(model);
        Assert.True(line.IsMapped);
        Assert.Equal(["order", "product"], line.Key.Parts.Select(p => p.Name));
        Assert.Equal(["OrderID", "ProductID"], line.Key.Parts.Select(p => p.Column));
        Assert.DoesNotContain(line.Fields, f => f.Name == "id");
        Assert.Equal(["order", "product", "quantity"], line.Fields.Select(f => f.Name));
    }

    [Fact]
    public void An_id_entry_on_a_composite_entity_is_KARU716_at_id()
    {
        var error = Assert.Single(EntityIdTests.Errors(MappedApp, Storage("    id: { column: OrderID }\n")), d => d.Code == Codes.StorageIncomplete);
        Assert.Contains("a composite-keyed entity has no 'id:' entry; its key columns go in 'columns:'", error.Message);
        Assert.Equal((12, 5), (error.Line, error.Col));
    }

    [Fact]
    public void A_missing_key_column_is_KARU716_like_any_other_field()
    {
        var error = Assert.Single(EntityIdTests.Errors(MappedApp, Storage("").Replace("      product: ProductID\n", "")), d => d.Code == Codes.StorageIncomplete);
        Assert.Contains("field 'product' has no column", error.Message);
    }
}
