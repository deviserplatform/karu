using Karu.Metamodel;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>Value-object paths in queries, conditions, user filters and views (add-children-and-value-objects group 7,
/// design D8). Fixtures voq-* copy customers-valid and add a second value field of the same value object
/// (<c>shipping</c>), an <c>Order</c> that references the customer, and one change each.</summary>
public class ValueObjectQueryRuleTests
{
    static string Fixture(string name) => Path.Combine(TestPaths.Fixtures, name);

    /// <summary>Every row is one diagnostic of the fixture: its code, position (line, column) and exact message. The
    /// fixture's expected.txt (checked by ModelLoaderTests) pins the full set.</summary>
    [Theory]
    // Whole value field in a path: select, where, orderBy, after a reference, conditions, user filters.
    [InlineData("voq-whole-select", "customers.app.yaml", 60, 20, Codes.ValueFieldMisuse, "query 'Q' uses 'billing', but a value field is selected by its parts, such as 'billing.line1'")]
    [InlineData("voq-whole-where", "customers.app.yaml", 61, 14, Codes.ValueFieldMisuse, "query 'Q' uses 'billing', but a value field is selected by its parts, such as 'billing.line1'")]
    [InlineData("voq-whole-orderby", "customers.app.yaml", 61, 15, Codes.ValueFieldMisuse, "query 'Q' uses 'billing', but a value field is selected by its parts, such as 'billing.line1'")]
    [InlineData("voq-whole-through-ref", "customers.app.yaml", 60, 25, Codes.ValueFieldMisuse, "query 'Q' uses 'customer.billing', but a value field is selected by its parts, such as 'billing.line1'")]
    [InlineData("voq-whole-readonlywhen", "customers.app.yaml", 13, 21, Codes.ValueFieldMisuse, "entity 'Customer' readonlyWhen uses 'billing', but a value field is selected by its parts, such as 'billing.line1'")]
    [InlineData("voq-whole-collection-readonlywhen", "customers.app.yaml", 23, 61, Codes.ValueFieldMisuse, "collection 'addresses' of entity 'Customer' readonlyWhen uses 'shipping', but a value field is selected by its parts, such as 'shipping.line1'")]
    [InlineData("voq-whole-available-when", "customers.app.yaml", 44, 22, Codes.ValueFieldMisuse, "command 'BlockCustomer' availableWhen uses 'billing', but a value field is selected by its parts, such as 'billing.line1'")]
    [InlineData("voq-whole-userfilter", "customers.ui.yaml", 7, 21, Codes.ValueFieldMisuse, "the grid of page 'CustomerList' uses 'billing', but a value field is selected by its parts, such as 'billing.line1'")]
    // A view may only compare user filters, so a whole value field in a view is not one.
    [InlineData("voq-view-on-whole-field", "customers.ui.yaml", 9, 21, Codes.UiViewField, "view 'V' of page 'CustomerList' compares 'billing', which is not a user filter of the page; did you mean 'billing.city'? Views of page 'CustomerList' may use only its user filters billing.city")]
    // Part names: unknown part (also after a reference), a path past a part, a bad value on a part.
    [InlineData("voq-unknown-part", "customers.app.yaml", 60, 20, Codes.QueryPathUnresolved, "query 'Q' uses 'billing.town', but value object 'Address' has no field 'town'. Fields: line1, line2, city, postalCode, country")]
    [InlineData("voq-unknown-part-through-ref", "customers.app.yaml", 60, 25, Codes.QueryPathUnresolved, "query 'Q' uses 'customer.shipping.cty', but value object 'Address' has no field 'cty'; did you mean 'city'?")]
    [InlineData("voq-part-of-part", "customers.app.yaml", 60, 20, Codes.PathNotReference, "query 'Q' uses 'billing.city.x', but 'city' is not a reference, so it has no field 'x'")]
    [InlineData("voq-part-bad-value", "customers.app.yaml", 61, 31, Codes.ConditionValue, "query 'Q' compares 'billing.country' with '5', but 'billing.country' is of type string and needs text (put numbers and true/false in quotes)")]
    // A child entity is not a query source.
    [InlineData("voq-from-child", "customers.app.yaml", 59, 11, Codes.ChildEntityMisuse, "'CustomerAddress' is a child of Customer; child entities are reached through their root 'Customer'")]
    public void Fixture_reports_the_diagnostic(string fixture, string file, int line, int col, string code, string message)
    {
        var found = ModelLoader.Load(Fixture(fixture)).Diagnostics.Where(d => d.Code == code && d.Line == line && d.Col == col).ToList();
        var d = Assert.Single(found);
        Assert.Equal(Severity.Error, d.Severity);
        Assert.EndsWith(file, d.File);
        Assert.Equal(message, d.Message);
    }

    /// <summary>Today the builder throws on a whole-value-field path; with the rules' errors it is never reached and
    /// returns the diagnostics instead.</summary>
    [Theory]
    [InlineData("voq-whole-select")]
    [InlineData("voq-whole-where")]
    [InlineData("voq-whole-orderby")]
    [InlineData("voq-whole-through-ref")]
    [InlineData("voq-whole-readonlywhen")]
    [InlineData("voq-whole-collection-readonlywhen")]
    [InlineData("voq-whole-available-when")]
    [InlineData("voq-whole-userfilter")]
    [InlineData("voq-view-on-whole-field")]
    [InlineData("voq-unknown-part")]
    [InlineData("voq-unknown-part-through-ref")]
    [InlineData("voq-part-of-part")]
    [InlineData("voq-part-bad-value")]
    [InlineData("voq-from-child")]
    public void Builder_returns_the_diagnostics_without_throwing(string fixture)
    {
        var build = MetamodelBuilder.Build(Fixture(fixture));
        Assert.Null(build.Model);
        Assert.Contains(build.Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void Part_paths_load_in_select_where_orderBy_conditions_filters_and_views_and_build()
    {
        var build = MetamodelBuilder.Build(Fixture("voq-valid"));
        Assert.Empty(build.Diagnostics);
        var model = build.Model!;

        var byCity = model.FindQuery("customers", "CustomersByCity")!;
        Assert.Equal(["name", "billing.city", "shipping.city", "billing.country"], byCity.Select);
        Assert.Equal([("billing.city", false), ("shipping.city", true)], byCity.OrderBy.Select(o => (o.Path, o.Descending)));
        var where = Assert.IsType<CondCompare>(byCity.Where);
        Assert.Equal(("billing.country", CondOp.Eq, "DE"), (where.Path, where.Op, where.Value));

        // After a reference, also into the second value field of the same value object.
        var orders = model.FindQuery("customers", "OrdersByCity")!;
        Assert.Equal(["reference", "customer.name", "customer.billing.city"], orders.Select);
        var isNull = Assert.IsType<CondCompare>(orders.Where);
        Assert.Equal(("customer.shipping.country", CondOp.IsNull), (isNull.Path, isNull.Op));
    }

    [Fact]
    public void Loading_a_fixture_with_whole_field_paths_reports_each_as_KARU316_only()
    {
        foreach (var fixture in new[] { "voq-whole-select", "voq-whole-where", "voq-whole-orderby", "voq-whole-through-ref" })
        {
            var d = Assert.Single(ModelLoader.Load(Fixture(fixture)).Diagnostics);
            Assert.Equal(Codes.ValueFieldMisuse, d.Code);
        }
    }
}
