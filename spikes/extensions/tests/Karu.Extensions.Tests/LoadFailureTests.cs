using Karu.Runtime;
using Karu.Sdk;
using Xunit;
using Record = Karu.Sdk.Record; // xunit also has a type named Record

namespace Karu.Extensions.Tests;

/// <summary>Question 4: every mismatch fails at load, not at call. Question 1: misspelt untyped field fires at call.</summary>
public sealed class LoadFailureTests
{
    public const string Usings = "using System; using System.Linq; using Karu.Sdk;\n";

    const string GoodRule = """
        [KaruContract("HasAtLeastOneLine")] public sealed class R : Rule { public override RuleResult Check(Record o) => RuleResult.Ok; }
        """;
    const string GoodCalc = """
        [KaruContract("OrderTotal")] public sealed class C : Calculation<decimal> { public override decimal Calculate(Record o) => 0m; }
        """;

    static ExtensionLoadException LoadFails(string name, string source) =>
        Assert.Throws<ExtensionLoadException>(() => ExtensionLoader.Load(Spike.Model, Spike.Compile(name, Usings + source)));

    [Fact]
    public void Contract_with_no_implementation()
    {
        var ex = LoadFails("MissingImpl", GoodCalc);
        Assert.Equal(["Contract 'HasAtLeastOneLine' (rule) has no implementation in MissingImpl."], ex.Errors);
    }

    [Fact]
    public void Implementation_of_the_wrong_kind()
    {
        var ex = LoadFails("WrongKind", GoodCalc + """
            [KaruContract("HasAtLeastOneLine")] public sealed class R : Calculation<bool> { public override bool Calculate(Record o) => true; }
            """);
        Assert.Equal(["R implements contract 'HasAtLeastOneLine' as a calculation, but the model declares it as a rule."], ex.Errors);
    }

    [Fact]
    public void Calculation_with_the_wrong_output_type()
    {
        var ex = LoadFails("WrongOutput", GoodRule + """
            [KaruContract("OrderTotal")] public sealed class C : Calculation<double> { public override double Calculate(Record o) => 0d; }
            """);
        Assert.Equal(["C returns Double, but contract 'OrderTotal' declares output 'decimal' (Decimal)."], ex.Errors);
    }

    [Fact]
    public void Implementation_for_a_contract_the_model_does_not_declare()
    {
        var ex = LoadFails("UnknownContract", GoodCalc + GoodRule + """
            [KaruContract("OrderTotl")] public sealed class X : Calculation<decimal> { public override decimal Calculate(Record o) => 0m; }
            """);
        Assert.Equal(["X implements contract 'OrderTotl', which the model does not declare."], ex.Errors);
    }

    [Fact]
    public void Two_implementations_of_one_contract()
    {
        var ex = LoadFails("Duplicate", GoodCalc + GoodRule + """
            [KaruContract("OrderTotal")] public sealed class C2 : Calculation<decimal> { public override decimal Calculate(Record o) => 1m; }
            """);
        Assert.Single(ex.Errors);
        Assert.StartsWith("Contract 'OrderTotal' has two implementations", ex.Errors[0]);
    }

    [Fact]
    public void All_errors_are_reported_together()
    {
        var ex = LoadFails("Everything", """
            [KaruContract("HasAtLeastOneLine")] public sealed class R : Calculation<bool> { public override bool Calculate(Record o) => true; }
            public sealed class NoAttr : Rule { public override RuleResult Check(Record o) => RuleResult.Ok; }
            """);
        Assert.Equal(3, ex.Errors.Count); // wrong kind, missing attribute, missing OrderTotal
    }

    [Fact]
    public async Task Misspelt_untyped_field_loads_fine_and_fails_only_when_called()
    {
        var dll = Spike.Compile("Misspelt", Usings + GoodRule + """
            [KaruContract("OrderTotal")] public sealed class C : Calculation<decimal>
            {
                public override decimal Calculate(Record o) =>
                    o.Children("lines").Sum(l => l.Get<int>("quantity") * l.Get<decimal>("unitPrise"));
            }
            """);
        var set = ExtensionLoader.Load(Spike.Model, dll); // no error at load
        try
        {
            var invoker = new InProcessInvoker(Spike.Model, set);
            // An order without lines never reaches the typo: the bug stays hidden.
            Assert.Equal(0m, (await invoker.InvokeAsync("OrderTotal", Spike.Json(Spike.OrderWithoutLines))).ValueAs<decimal>());

            var ex = await Assert.ThrowsAsync<ExtensionInvocationException>(() => invoker.InvokeAsync("OrderTotal", Spike.Json(Spike.OrderWithTwoLines)));
            Assert.IsType<UnknownFieldException>(ex.InnerException);
            Assert.Equal("Contract 'OrderTotal' failed: Entity 'OrderLine' has no field 'unitPrise'. Did you mean 'unitPrice'? Known: product, quantity, unitPrice.", ex.Message);
        }
        finally { set.Unload(); }
    }

    [Fact]
    public void Record_api_errors_are_specific()
    {
        var order = Record.FromJson(Spike.Json(Spike.OrderWithTwoLines), Spike.Model.Entity("Order"), Spike.Model.Entity);
        Assert.Equal("Entity 'Order' has no child collection 'line'. Did you mean 'lines'? Known: lines.",
            Assert.Throws<UnknownFieldException>(() => order.Children("line")).Message);
        Assert.Equal("Order.number is string (String); it cannot be read as Int32.",
            Assert.Throws<InvalidCastException>(() => order.Get<int>("number")).Message);
        Assert.Equal("Order.total is null; read it as Decimal? instead.",
            Assert.Throws<InvalidOperationException>(() => order.Get<decimal>("total")).Message);
        Assert.Null(order.Get<decimal?>("total"));
        Assert.Equal(2m, order.Children("lines")[0].Get<decimal>("quantity")); // int widens to decimal
    }

    [Fact]
    public async Task Rule_error_on_a_field_the_entity_does_not_have_is_rejected()
    {
        var dll = Spike.Compile("BadField", Usings + GoodCalc + """
            [KaruContract("HasAtLeastOneLine")] public sealed class R : Rule { public override RuleResult Check(Record o) => RuleResult.Fail("line", "x"); }
            """);
        var set = ExtensionLoader.Load(Spike.Model, dll);
        try
        {
            var ex = await Assert.ThrowsAsync<ExtensionInvocationException>(() =>
                new InProcessInvoker(Spike.Model, set).InvokeAsync("HasAtLeastOneLine", Spike.Json(Spike.OrderWithoutLines)));
            Assert.Contains("'line', which is not a member of Order", ex.Message);
        }
        finally { set.Unload(); }
    }
}
