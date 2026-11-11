using System.Text.Json;
using Karu.Extensions.Sdk;

namespace Karu.Extensions.Tests;

// Row filters of this test assembly, bound by hand (no attribute: the matcher never binds them).

/// <summary>The README example (without its attribute, so the matcher tests of this assembly never see it): managers see
/// everything, everyone else no Draft products.</summary>
public sealed class ProductsForRoleExample : RowFilter
{
    // Managers see every product; everyone else sees no Draft products.
    public override Condition? Filter(RowFilterContext context) =>
        context.HasRole("Manager") ? null : Condition.Ne("status", "Draft");
}

public sealed class ThrowingRowFilter : RowFilter
{
    public override Condition? Filter(RowFilterContext context) => throw new InvalidOperationException("filter boom");
}

/// <summary>Echoes the context into the condition, to prove what the filter receives.</summary>
public sealed class EchoRowFilter : RowFilter
{
    public override Condition? Filter(RowFilterContext context) => Condition.All(
        Condition.Eq("sku", context.Entity),
        Condition.Eq("name", context.User ?? "(none)"),
        Condition.In("status", context.Roles.Order(StringComparer.Ordinal).ToArray().AsEnumerable()));
}

public sealed class FactoryMisuseRowFilter : RowFilter
{
    public override Condition? Filter(RowFilterContext context) => Condition.All();
}

public sealed class RowFilterTests
{
    const string Contract = "Catalogue.ProductsForRole";

    static BoundContract Bind(object filter, string name = Contract) =>
        new(new ContractSchema(name, ContractKind.RowFilter, TestSchemas.Product, null), filter);

    static Task<InvocationResult> Run(object filter, string? user, params string[] roles) =>
        new InProcessInvoker([Bind(filter)]).InvokeAsync(Contract, Input(Contract, "Catalogue.Product", user, roles));

    static JsonElement Input(string contract, string entity, string? user, params string[] roles) =>
        new RowFilterInput(contract, entity, user, roles).ToJson();

    // 5.1 / 5.2

    [Fact]
    public async Task Manager_sees_everything()
    {
        var result = await Run(new ProductsForRoleExample(), "manager.dev", "Manager", "Sales");
        Assert.Null(result.Failure);
        Assert.Equal(ContractKind.RowFilter, result.Kind);
        Assert.Null(result.Condition); // no restriction
        Assert.Equal("""{"contract":"Catalogue.ProductsForRole","kind":"rowFilter","condition":null}""", result.ToJson());
    }

    [Fact]
    public async Task Sales_sees_no_drafts()
    {
        var result = await Run(new ProductsForRoleExample(), "sales.dev", "Sales");
        Assert.Null(result.Failure);
        Assert.Equal("""{"field":"status","op":"ne","value":"Draft"}""", result.Condition!.Value.GetRawText());
        Assert.Equal("""{"contract":"Catalogue.ProductsForRole","kind":"rowFilter","condition":{"field":"status","op":"ne","value":"Draft"}}""", result.ToJson());
    }

    [Fact]
    public async Task A_caller_without_roles_or_user_is_filtered()
    {
        var result = await Run(new ProductsForRoleExample(), null);
        Assert.Equal("""{"field":"status","op":"ne","value":"Draft"}""", result.Condition!.Value.GetRawText());
    }

    [Fact]
    public async Task The_filter_receives_entity_user_and_roles()
    {
        var result = await Run(new EchoRowFilter(), "sales.dev", "Sales", "Auditor");
        Assert.Equal("""{"all":[{"field":"sku","op":"eq","value":"Catalogue.Product"},{"field":"name","op":"eq","value":"sales.dev"},{"field":"status","op":"in","value":["Auditor","Sales"]}]}""",
            result.Condition!.Value.GetRawText());
        Assert.Contains("\"name\",\"op\":\"eq\",\"value\":\"(none)\"", (await Run(new EchoRowFilter(), null, "Sales")).Condition!.Value.GetRawText());
    }

    [Fact]
    public async Task An_exception_becomes_a_failure_naming_the_contract()
    {
        var result = await Run(new ThrowingRowFilter(), "sales.dev", "Sales");
        Assert.Equal("Contract 'Catalogue.ProductsForRole' failed: filter boom", result.Failure);
        Assert.Equal(ContractKind.RowFilter, result.Kind);
        Assert.Null(result.Condition);
        Assert.Equal("""{"contract":"Catalogue.ProductsForRole","kind":"rowFilter","failure":"Contract 'Catalogue.ProductsForRole' failed: filter boom"}""", result.ToJson());
    }

    [Fact]
    public async Task A_misused_condition_factory_is_a_failure_not_an_unfiltered_result()
    {
        var result = await Run(new FactoryMisuseRowFilter(), "sales.dev", "Sales");
        Assert.StartsWith("Contract 'Catalogue.ProductsForRole' failed: 'all' needs at least one condition.", result.Failure);
        Assert.Null(result.Condition);
    }

    [Fact]
    public async Task An_input_for_another_contract_or_entity_is_a_failure()
    {
        var invoker = new InProcessInvoker([Bind(new ProductsForRoleExample())]);
        var otherContract = await invoker.InvokeAsync(Contract, Input("Catalogue.Other", "Catalogue.Product", null));
        Assert.Contains("is for contract 'Catalogue.Other', not 'Catalogue.ProductsForRole'", otherContract.Failure);
        var otherEntity = await invoker.InvokeAsync(Contract, Input(Contract, "Catalogue.Brand", null));
        Assert.Contains("filters 'Catalogue.Product'", otherEntity.Failure);
        var record = await invoker.InvokeAsync(Contract, TestSchemas.Json("""{"sku":"x"}"""));
        Assert.StartsWith("Contract 'Catalogue.ProductsForRole' failed: a row filter input", record.Failure);
        Assert.Equal(ContractKind.RowFilter, record.Kind);
    }

    [Fact]
    public async Task An_unknown_contract_fails_without_a_kind()
    {
        var invoker = new InProcessInvoker([Bind(new ProductsForRoleExample())]);
        var result = await invoker.InvokeAsync("Catalogue.Missing", Input("Catalogue.Missing", "Catalogue.Product", null));
        Assert.Equal("Contract 'Catalogue.Missing' is not bound in this invoker.", result.Failure);
        Assert.Null(result.Kind);
    }

    [Fact]
    public void Binding_checks_the_implementation_interface()
    {
        var wrong = Assert.Throws<ArgumentException>(() => Bind(new IsPremium()));
        Assert.Contains("is a row filter, but", wrong.Message);
        Assert.Contains("IRowFilter", wrong.Message);
        var schema = new ContractSchema("Catalogue.IsPremium", ContractKind.Calculation, TestSchemas.Product, FieldKind.Bool);
        Assert.Throws<ArgumentException>(() => new BoundContract(schema, new ProductsForRoleExample()));
    }
}
