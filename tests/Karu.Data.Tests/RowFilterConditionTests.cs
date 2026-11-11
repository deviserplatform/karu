using System.Text.Json;
using Karu.Data.Records;
using Karu.Data.RowFilters;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Data.Tests;

/// <summary>add-conditions-audit-row-filter D8: <see cref="RowFilterSource"/> invokes the entity's row filter contract,
/// parses the condition with <see cref="ConditionJson"/> against the entity and refuses anything the model cannot back.</summary>
public class RowFilterConditionTests
{
    private const string Contract = "Catalogue.ProductsForRole";

    private static FieldDef F(string entity, string name, FieldType type, bool required = false, IReadOnlyList<string>? values = null,
        string? computed = null, bool stored = false) =>
        new(name, type, Naming.Column(name), Label.ForField("catalogue", entity, name), required: required,
            enumValues: values, precision: 12, scale: 2, computed: computed, stored: stored);

    private static FieldDef Ref(string entity, string name, string target) =>
        new(name, FieldType.Ref, Naming.ReferenceColumn(name), Label.ForField("catalogue", entity, name),
            target: new ReferenceTarget("Catalogue." + target, Naming.Table("catalogue", target)));

    private static readonly ValueObjectDef Address = new("catalogue", "Address",
        [new FieldDef("city", FieldType.String, "city", Label.ForField("catalogue", "Address", "city")),
         new FieldDef("zip", FieldType.String, "zip", Label.ForField("catalogue", "Address", "zip"))]);

    private static readonly EntityDef Brand = new("catalogue", "Brand", [F("Brand", "name", FieldType.String, required: true)]);

    private static readonly EntityDef Product = new("catalogue", "Product",
    [
        F("Product", "sku", FieldType.String, required: true),
        Ref("Product", "brand", "Brand"),
        F("Product", "price", FieldType.Decimal),
        F("Product", "active", FieldType.Bool),
        F("Product", "status", FieldType.Enum, required: true, values: ["Draft", "Active", "Discontinued"]),
        F("Product", "isPremium", FieldType.Bool, computed: "Catalogue.IsPremium"),
        F("Product", "stored", FieldType.Bool, computed: "Catalogue.IsPremium", stored: true),
        FieldDef.ForValue("billing", Label.ForField("catalogue", "Product", "billing"), Address),
    ]) { RowFilter = Contract };

    private static readonly EntityDef Plain = new("catalogue", "Plain", [F("Plain", "name", FieldType.String)]);

    private static readonly AppModel Model = new("t", "T",
        [new FeatureDef("catalogue", "Catalogue", [Brand, Product, Plain])], new DataSourceDef("default", "sqlite", null));

    private static readonly Caller Sales = new("sales.dev", new HashSet<string> { "Sales", "Clerk" });

    private sealed class Fake(Func<string, JsonElement, InvocationResult> invoke) : IExtensionInvoker
    {
        public List<(string Contract, JsonElement Input)> Calls { get; } = [];

        public Task<InvocationResult> InvokeAsync(string contract, JsonElement input, CancellationToken ct = default)
        {
            Calls.Add((contract, input.Clone()));
            return Task.FromResult(invoke(contract, input));
        }
    }

    private static Fake Returns(string? conditionJson) => new((c, _) => InvocationResult.ForRowFilter(c,
        conditionJson is null ? null : JsonDocument.Parse(conditionJson).RootElement));

    private static ExtensionFailedException Refused(string conditionJson)
    {
        var e = Assert.Throws<ExtensionFailedException>(() => new RowFilterSource(Model, Returns(conditionJson)).For(Product, Sales));
        Assert.Equal(Contract, e.Contract);
        Assert.Contains(Contract, e.Failure);
        Assert.Equal(e.Failure, e.Message);
        return e;
    }

    [Fact]
    public void An_entity_without_a_row_filter_is_not_invoked()
    {
        var invoker = Returns("""{"field":"name","op":"eq","value":"x"}""");
        Assert.Null(new RowFilterSource(Model, invoker).For(Plain, Sales));
        Assert.Empty(invoker.Calls);
        Assert.Null(new RowFilterSource(Model, null).For(Plain, Sales)); // no invoker needed either
    }

    [Fact]
    public void User_and_roles_are_passed_sorted()
    {
        var invoker = Returns(null);
        Assert.Null(new RowFilterSource(Model, invoker).For(Product, Sales));
        var (contract, input) = Assert.Single(invoker.Calls);
        Assert.Equal(Contract, contract);
        Assert.Equal(Contract, input.GetProperty("contract").GetString());
        Assert.Equal("rowFilter", input.GetProperty("kind").GetString());
        Assert.Equal("Catalogue.Product", input.GetProperty("entity").GetString());
        Assert.Equal("sales.dev", input.GetProperty("user").GetString());
        Assert.Equal(new[] { "Clerk", "Sales" }, input.GetProperty("roles").EnumerateArray().Select(r => r.GetString()!).ToArray());
    }

    [Fact]
    public void Caller_without_a_name_passes_null_and_the_unrestricted_caller_passes_no_user_and_no_roles()
    {
        var invoker = Returns(null);
        var source = new RowFilterSource(Model, invoker);
        source.For(Product, new Caller(null, new HashSet<string> { "Sales" }));
        Assert.Equal(JsonValueKind.Null, invoker.Calls[0].Input.GetProperty("user").ValueKind);
        Assert.Single(invoker.Calls[0].Input.GetProperty("roles").EnumerateArray());

        source.For(Product, Caller.Unrestricted); // still invokes the filter
        Assert.Equal(2, invoker.Calls.Count);
        Assert.Equal(JsonValueKind.Null, invoker.Calls[1].Input.GetProperty("user").ValueKind);
        Assert.Empty(invoker.Calls[1].Input.GetProperty("roles").EnumerateArray());
    }

    [Fact]
    public void Every_call_invokes_the_contract_again()
    {
        var invoker = Returns(null);
        var source = new RowFilterSource(Model, invoker);
        source.For(Product, Sales);
        source.For(Product, Sales);
        Assert.Equal(2, invoker.Calls.Count);
    }

    [Fact]
    public void No_restriction_is_null()
    {
        Assert.Null(new RowFilterSource(Model, Returns(null)).For(Product, Sales));
    }

    [Fact]
    public void A_valid_condition_is_parsed_with_typed_values()
    {
        var c = new RowFilterSource(Model, Returns("""{"field":"status","op":"ne","value":"Draft"}""")).For(Product, Sales);
        Assert.Equal(new CondCompare("status", CondOp.Ne, "Draft"), c);
    }

    [Fact]
    public void Reference_chains_and_value_parts_are_allowed()
    {
        var c = new RowFilterSource(Model, Returns(
            """{"all":[{"field":"brand.name","op":"startsWith","value":"Lu"},{"field":"billing.city","op":"eq","value":"Oslo"},{"field":"brand","op":"in","value":[1,2]},{"field":"price","op":"ge","value":"10.50"}]}"""))
            .For(Product, Sales);
        var all = Assert.IsType<CondAll>(c);
        Assert.Equal(["brand.name", "billing.city", "brand", "price"], all.Items.Cast<CondCompare>().Select(i => i.Path));
        Assert.Equal(10.50m, ((CondCompare)all.Items[3]).Value);
    }

    [Fact]
    public void A_throwing_filter_is_an_extension_failure_naming_the_contract()
    {
        var invoker = new Fake((c, _) => InvocationResult.ForFailure(c, Karu.Extensions.Sdk.ContractKind.RowFilter, $"Contract '{c}' failed: filter boom"));
        var e = Assert.Throws<ExtensionFailedException>(() => new RowFilterSource(Model, invoker).For(Product, Sales));
        Assert.Equal(Contract, e.Contract);
        Assert.Equal($"Contract '{Contract}' failed: filter boom", e.Failure);
        Assert.Equal($"{Contract} failed.", e.PublicMessage);
    }

    [Fact]
    public void An_unbound_contract_is_an_extension_failure()
    {
        var invoker = new Fake((c, _) => InvocationResult.ForFailure(c, null, $"Contract '{c}' is not bound in this invoker."));
        var e = Assert.Throws<ExtensionFailedException>(() => new RowFilterSource(Model, invoker).For(Product, Sales));
        Assert.Equal(Contract, e.Contract);
        Assert.Contains("not bound", e.Failure);
    }

    [Fact]
    public void A_missing_invoker_is_an_extension_failure()
    {
        var e = Assert.Throws<ExtensionFailedException>(() => new RowFilterSource(Model, null).For(Product, Sales));
        Assert.Equal(Contract, e.Contract);
        Assert.Contains("IExtensionInvoker", e.Failure);
    }

    [Fact]
    public void A_result_of_another_kind_is_an_extension_failure()
    {
        var invoker = new Fake((c, _) => InvocationResult.ForOutcome(c, []));
        var e = Assert.Throws<ExtensionFailedException>(() => new RowFilterSource(Model, invoker).For(Product, Sales));
        Assert.Equal(Contract, e.Contract);
        Assert.Contains("no row filter result", e.Failure);
    }

    [Fact]
    public void Unknown_field()
    {
        var e = Refused("""{"field":"tenant","op":"eq","value":"A"}""");
        Assert.Contains("Unknown field 'tenant'", e.Failure);
        Assert.Contains("Catalogue.Product", e.Failure);
    }

    [Theory]
    [InlineData("""{"field":"brand.nope","op":"eq","value":"A"}""")]            // unknown field behind a reference
    [InlineData("""{"field":"sku.name","op":"eq","value":"A"}""")]              // not a reference
    [InlineData("""{"field":"billing.nope","op":"eq","value":"A"}""")]          // unknown part
    [InlineData("""{"field":"billing.city.x","op":"eq","value":"A"}""")]        // beyond a part
    [InlineData("""{"field":"isPremium.x","op":"eq","value":true}""")]
    public void Unresolvable_paths(string json) => Assert.Contains("Unknown field", Refused(json).Failure);

    [Fact]
    public void Wrong_operator_for_the_type()
    {
        Assert.Contains("'lt'", Refused("""{"field":"status","op":"lt","value":"Draft"}""").Failure);
        Assert.Contains("'contains'", Refused("""{"field":"price","op":"contains","value":"1"}""").Failure);
        Assert.Contains("'gt'", Refused("""{"field":"active","op":"gt","value":true}""").Failure);
        Assert.Contains("'startsWith'", Refused("""{"field":"brand","op":"startsWith","value":"1"}""").Failure);
    }

    [Fact]
    public void Wrong_value_type()
    {
        Refused("""{"field":"price","op":"ge","value":"abc"}""");
        Refused("""{"field":"active","op":"eq","value":"yes"}""");
        Refused("""{"field":"status","op":"eq","value":"Archived"}""");
        Refused("""{"field":"brand","op":"eq","value":"x"}""");
        Refused("""{"field":"status","op":"in","value":["Draft",3]}""");
    }

    [Fact]
    public void DeletedAt_is_refused()
    {
        Assert.Contains("soft-delete", Refused("""{"field":"deletedAt","op":"isNull"}""").Failure);
        Refused("""{"field":"brand.deletedAt","op":"isNull"}""");
    }

    [Fact]
    public void A_computed_field_that_is_not_stored_is_refused_and_a_stored_one_is_allowed()
    {
        Assert.Contains("computed", Refused("""{"field":"isPremium","op":"eq","value":true}""").Failure);
        var c = new RowFilterSource(Model, Returns("""{"field":"stored","op":"eq","value":true}""")).For(Product, Sales);
        Assert.Equal(new CondCompare("stored", CondOp.Eq, true), c);
    }

    [Fact]
    public void A_whole_value_field_is_refused()
    {
        Assert.Contains("value field", Refused("""{"field":"billing","op":"isNull"}""").Failure);
    }

    [Fact]
    public void Malformed_shapes_are_refused()
    {
        Refused("""{"all":[]}""");
        Refused("""{"status":"Draft"}""");
        Refused("""{"field":"status","op":"eq"}""");
        Refused("""{}""");
    }
}
