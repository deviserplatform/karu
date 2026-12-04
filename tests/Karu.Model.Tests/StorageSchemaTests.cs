using Karu.Model.Diagnostics;
using Karu.Model.Schema;
using Karu.Model.Yaml;

namespace Karu.Model.Tests;

/// <summary>Schema part of add-storage-mapping group 1: infra/storage/&lt;feature&gt;.yaml (design D2).</summary>
public class StorageSchemaTests
{
    const string Example = """
        dialect: postgresql
        entities:
          Order:
            mode: mapped
            schema: sales
            table: Orders
            id: { column: OrderID, generate: identity, type: integer }
            owner: OrderID
            columns:
              customer: CustomerID
              orderDate: { column: OrderDate, type: timestamp }
              shipTo: { line1: ShipAddress, city: ShipCity }
            softDelete: { column: CancelledAt, kind: timestamp, type: timestamp }
            delete: hard
            readOnly: true
            ignore: [RowVersion]
        """;

    static IReadOnlyList<Diagnostic> Check(string yaml)
    {
        var diagnostics = new List<Diagnostic>();
        var file = YamlTreeLoader.LoadText(yaml, "infra/storage/sales.yaml", diagnostics);
        diagnostics.AddRange(new SchemaCheck().Validate(file, SchemaCheck.Storage));
        return diagnostics;
    }

    static (int Line, int Col) At(string text, string token)
    {
        var offset = text.IndexOf(token, StringComparison.Ordinal);
        Assert.True(offset >= 0, $"Token {token} not found");
        return (text[..offset].Count(c => c == '\n') + 1, offset - text.LastIndexOf('\n', offset));
    }

    [Fact]
    public void The_design_example_passes_the_schema() => Assert.Empty(Check(Example));

    [Theory]
    [InlineData("{}")]
    [InlineData("entities: {}")]
    [InlineData("entities: { Product: { mode: managed } }")]
    [InlineData("entities: { Country: { mode: mapped, table: Countries, id: { column: Code, generate: none }, columns: { name: CountryName }, readOnly: true } }")]
    [InlineData("entities: { Employee: { id: { column: employee_id, generate: { sequence: employee_seq } } } }")]
    [InlineData("entities: { Order: { id: { column: id, generate: default } } }")]
    public void Other_valid_shapes_pass(string yaml) => Assert.Empty(Check(yaml));

    [Fact]
    public void Unknown_storage_key_lists_the_allowed_keys()
    {
        var yaml = Example.Replace("table: Orders", "tableName: Orders");
        var d = Assert.Single(Check(yaml));
        Assert.Equal(Codes.UnknownKey, d.Code);
        Assert.Equal("infra/storage/sales.yaml", d.File);
        Assert.Equal(At(yaml, "tableName"), (d.Line, d.Col));
        Assert.Contains("unknown key 'tableName' in entity 'Order'", d.Message);
        Assert.EndsWith("Allowed keys: mode, schema, table, id, owner, columns, softDelete, delete, readOnly, ignore", d.Message);
    }

    [Fact]
    public void Unknown_top_level_key_lists_dialect_and_entities()
    {
        var d = Assert.Single(Check("entity: {}\n"));
        Assert.Equal(Codes.UnknownKey, d.Code);
        Assert.EndsWith("Allowed keys: dialect, entities", d.Message);
    }

    [Fact]
    public void Generate_uuidv7_is_refused_and_the_allowed_values_are_listed()
    {
        var yaml = Example.Replace("generate: identity", "generate: uuidv7");
        var d = Assert.Single(Check(yaml));
        Assert.Equal(Codes.NotAllowedValue, d.Code);
        Assert.Equal(At(yaml, "uuidv7"), (d.Line, d.Col));
        Assert.EndsWith("Use one of: identity, default, none", d.Message);
    }

    [Fact]
    public void Soft_delete_kind_deleted_is_refused()
    {
        var yaml = Example.Replace("kind: timestamp", "kind: deleted");
        var d = Assert.Single(Check(yaml));
        Assert.Equal(Codes.NotAllowedValue, d.Code);
        Assert.Equal(At(yaml, "deleted"), (d.Line, d.Col));
        Assert.EndsWith("Use one of: timestamp, flag", d.Message);
    }

    [Theory]
    [InlineData("customer: Customer.ID", "Customer.ID")]
    [InlineData("customer: { column: Sales.CustomerID }", "Sales.CustomerID")]
    [InlineData("shipTo: { line1: Ship.Address, city: ShipCity }", "Ship.Address")]
    public void A_column_name_with_a_dot_is_refused_by_the_pattern(string entry, string name)
    {
        var yaml = Example.Replace("customer: CustomerID", entry.StartsWith("customer") ? entry : "customer: CustomerID")
            .Replace("shipTo: { line1: ShipAddress, city: ShipCity }", entry.StartsWith("shipTo") ? entry : "shipTo: { line1: ShipAddress, city: ShipCity }");
        var d = Assert.Single(Check(yaml));
        Assert.Equal(Codes.BadPattern, d.Code);
        Assert.Equal(At(yaml, name), (d.Line, d.Col));
        Assert.Contains("does not match the required pattern", d.Message);
    }

    [Fact]
    public void A_table_or_schema_name_with_a_dot_is_refused()
    {
        foreach (var (from, to) in new[] { ("table: Orders", "table: sales.Orders"), ("schema: sales", "schema: my.sales"), ("owner: OrderID", "owner: Orders.OrderID") })
        {
            var d = Assert.Single(Check(Example.Replace(from, to)));
            Assert.Equal(Codes.BadPattern, d.Code);
        }
    }

    [Fact]
    public void The_columns_label_names_the_column_in_messages()
    {
        var yaml = Example.Replace("customer: CustomerID", "customer: 5");
        var d = Assert.Single(Check(yaml));
        Assert.Equal(Codes.WrongType, d.Code);
        Assert.Contains("column 'customer' of entity 'Order'", d.Message);
    }

    [Theory]
    [InlineData("entities: { order: { mode: mapped } }")]
    [InlineData("entities: { Order: { mode: virtual } }")]
    [InlineData("entities: { Order: { delete: soft } }")]
    [InlineData("entities: { Order: { readOnly: yes please } }")]
    [InlineData("entities: { Order: { id: { generate: identity } } }")]
    [InlineData("entities: { Order: { id: { column: A, generate: { name: s } } } }")]
    [InlineData("entities: { Order: { softDelete: { column: A } } }")]
    [InlineData("entities: { Order: { ignore: Row } }")]
    public void Malformed_entries_are_refused(string yaml) => Assert.NotEmpty(Check(yaml));
}
