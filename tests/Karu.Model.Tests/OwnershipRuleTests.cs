using Karu.Metamodel;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>Record ownership in the model (add-record-ownership group 1, design D1): the metamodel of a valid model, and
/// each new code at its key.</summary>
public sealed class OwnershipRuleTests
{
    const string Customers = """
        entities:
          Customer:
            fields:
              owner: { type: string, max: 300, unique: true }
              name: string
            ownership: { field: owner, staff: [Support] }
        """;

    const string Sales = """
        entities:
          Order:
            aggregate: true
            fields:
              owner: { type: string, max: 300 }
              customer: Customers.Customer
              memo: string?
            children:
              lines: OrderLine
            ownership: { field: owner, staff: [Support] }
          OrderLine:
            fields:
              quantity: int
          PaymentAttempt:
            fields:
              order: Order
              amount: decimal
            ownership: { via: order }
          Coupon:
            fields:
              code: string
        commands:
          Note:
            on: Order
            input:
              text: string
            sets:
              memo: $input.text
        permissions:
          Note: [Customer]
        """;

    static T WithModel<T>(string sales, string customers, Func<string, T> use)
    {
        var root = Path.Combine(Path.GetTempPath(), "karu-ownership-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "infra"));
        try
        {
            File.WriteAllText(Path.Combine(root, "app.yaml"), "schemaVersion: 1\nname: shop\nfeatures: [customers, sales]\nroles: [Customer, Support]\n");
            File.WriteAllText(Path.Combine(root, "infra/datasources.yaml"), "default: { dialect: sqlite, file: data/shop.db }\n");
            File.WriteAllText(Path.Combine(root, "infra/identity.yaml"),
                "devIdentity:\n  users:\n    - { name: ann, roles: [Customer] }\n    - { name: sue, roles: [Support] }\n");
            foreach (var (name, text) in new[] { ("customers", customers), ("sales", sales) })
            {
                Directory.CreateDirectory(Path.Combine(root, "features", name));
                File.WriteAllText(Path.Combine(root, "features", name, name + ".app.yaml"), text);
            }
            return use(root);
        }
        finally { Directory.Delete(root, true); }
    }

    static List<Diagnostic> Errors(string sales = Sales, string customers = Customers) =>
        WithModel(sales, customers, root => ModelLoader.Load(root).Diagnostics.Where(d => d.Severity == Severity.Error).ToList());

    /// <summary>The only error; its code, file, line (1-based, of the text that contains <paramref name="at"/>) and column.</summary>
    static Diagnostic Single(string code, string at, string sales = Sales, string customers = Customers, int col = 0)
    {
        var d = Assert.Single(Errors(sales, customers));
        Assert.Equal(code, d.Code);
        var text = d.File.EndsWith("sales.app.yaml", StringComparison.Ordinal) ? sales : customers;
        var line = text.Split('\n').ToList().FindIndex(l => l.Contains(at, StringComparison.Ordinal)) + 1;
        Assert.Equal(line, d.Line);
        if (col > 0) Assert.Equal(col, d.Col);
        return d;
    }

    [Fact]
    public void A_valid_model_builds_ownership_and_a_read_only_owner_field()
    {
        Assert.Empty(Errors());
        var model = WithModel(Sales, Customers, root =>
        {
            var result = MetamodelBuilder.Build(root);
            Assert.True(result.Model != null, string.Join("\n", result.Diagnostics));
            return result.Model!;
        });
        var customer = model.FindEntity("Customers.Customer")!;
        Assert.Equal("owner", customer.Ownership!.Field);
        Assert.Null(customer.Ownership.Via);
        Assert.Equal(["Support"], customer.Ownership.Staff);
        Assert.True(customer.Field("owner")!.ReadOnly);
        Assert.True(customer.IsOwnerField(customer.Field("owner")!));
        Assert.False(customer.Field("name")!.ReadOnly);
        var payment = model.FindEntity("Sales.PaymentAttempt")!;
        Assert.Equal("order", payment.Ownership!.Via);
        Assert.Empty(payment.Ownership.Staff);
        Assert.Null(model.FindEntity("Sales.Coupon")!.Ownership);
    }

    [Fact]
    public void An_owner_field_of_another_type_is_KARU332()
    {
        var d = Single(Codes.OwnershipField, "ownership: { field: owner",
            customers: Customers.Replace("owner: { type: string, max: 300, unique: true }", "owner: { type: int }"), col: 25);
        Assert.Equal("the owner field of Customer must be a declared string field, but 'owner' is of type int", d.Message);
    }

    [Fact]
    public void A_missing_owner_field_is_KARU332_with_a_suggestion()
    {
        var d = Single(Codes.OwnershipField, "ownership: { field: ownr",
            customers: Customers.Replace("field: owner", "field: ownr"));
        Assert.Equal("the owner field of Customer must be a declared string field, but Customer has no field 'ownr'; did you mean 'owner'?", d.Message);
    }

    [Theory]
    [InlineData("requiredWhen: { field: name, op: isNull }", "requiredWhen")]
    [InlineData("readonlyWhen: { field: name, op: isNull }", "readonlyWhen")]
    public void An_owner_field_with_a_condition_is_KARU332(string extra, string key)
    {
        var d = Single(Codes.OwnershipField, "ownership: { field: owner",
            customers: Customers.Replace("max: 300, unique: true }", "max: 300, " + extra + " }"));
        Assert.Contains($"must be a declared string field without {key};", d.Message);
    }

    [Fact]
    public void Via_an_entity_without_ownership_is_KARU333()
    {
        var sales = Sales.Replace("order: Order\n      amount", "order: Order\n      coupon: Coupon\n      amount").Replace("via: order", "via: coupon");
        var d = Single(Codes.OwnershipVia, "ownership: { via: coupon", sales);
        Assert.Equal("the ownership of PaymentAttempt is via 'coupon', which must be a reference to an entity with an ownership by field, " +
            "but Sales.Coupon declares no ownership; add ownership: { field: owner } to Coupon", d.Message);
    }

    [Fact]
    public void Via_a_field_that_is_no_reference_is_KARU333()
    {
        var d = Single(Codes.OwnershipVia, "ownership: { via: amount", Sales.Replace("via: order", "via: amount"));
        Assert.StartsWith("the ownership of PaymentAttempt is via 'amount', which must be a reference", d.Message);
        Assert.Contains("has no reference field 'amount'", d.Message);
    }

    [Fact]
    public void Via_an_entity_owned_via_a_reference_is_KARU333()
    {
        var sales = Sales.Replace("""
              Coupon:
                fields:
                  code: string
            """, """
              Coupon:
                fields:
                  code: string
              Refund:
                fields:
                  attempt: PaymentAttempt
                ownership: { via: attempt }
            """);
        var d = Single(Codes.OwnershipVia, "ownership: { via: attempt", sales);
        Assert.EndsWith("but Sales.PaymentAttempt is itself owned via a reference; reference the entity that holds the owner field instead", d.Message);
    }

    [Theory]
    [InlineData("ownership: { field: owner, staff: [Support] }", "ownership: { field: owner, via: customer }")]
    [InlineData("ownership: { field: owner, staff: [Support] }", "ownership: { staff: [Support] }")]
    public void Both_or_neither_of_field_and_via_is_KARU334(string from, string to)
    {
        var sales = Sales.Replace(from, to);
        var d = Single(Codes.OwnershipShape, to, sales, col: 5);
        Assert.Equal("the ownership of Order declares exactly one of field (the string field that holds the owner) and via (a reference to an owned entity)", d.Message);
    }

    [Fact]
    public void Staff_with_via_is_KARU334_at_staff()
    {
        var d = Single(Codes.OwnershipShape, "via: order, staff", Sales.Replace("{ via: order }", "{ via: order, staff: [Support] }"));
        Assert.StartsWith("staff belongs to an ownership with field;", d.Message);
    }

    [Fact]
    public void Ownership_on_a_child_entity_is_KARU334()
    {
        var sales = Sales.Replace("      quantity: int\n", "      quantity: int\n    ownership: { via: quantity }\n");
        var d = Single(Codes.OwnershipShape, "ownership: { via: quantity", sales);
        Assert.Equal("OrderLine is a child entity; its rows belong to the owner of its Order and cannot have an ownership", d.Message);
    }

    [Fact]
    public void Sets_on_the_owner_field_is_KARU335()
    {
        var d = Single(Codes.OwnerSet, "owner: $input.text", Sales.Replace("memo: $input.text", "owner: $input.text"));
        Assert.Contains("'owner' is the owner field of 'Order'", d.Message);
    }

    [Theory]
    [InlineData("Suport", Codes.UndeclaredRole)]
    [InlineData("System", Codes.SystemPermission)]
    public void Staff_roles_are_declared_roles(string role, string code)
    {
        var d = Single(code, "staff: [" + role, customers: Customers.Replace("staff: [Support]", "staff: [" + role + "]"));
        Assert.Contains("the staff roles of the ownership of 'Customer'", d.Message);
    }

    [Fact]
    public void A_sql_query_over_an_owned_entity_is_KARU822() =>
        ExtFixture.Single("sql-query-owned-no-unfiltered", ExtFixture.App, 17, 13, Codes.SqlUnfiltered,
            "the SQL is not filtered by the ownership of Catalogue.Product; sql query 'BrandSummary' must say unfiltered: true to read it");
}
