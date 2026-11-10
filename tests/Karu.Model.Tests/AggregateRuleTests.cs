using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>Aggregate and child-entity rules (add-children-and-value-objects group 2, design D4/D10): collection declarations, uses of a child on its own and the UI rules. Fixtures agg-* copy the customers-valid model with one change each.</summary>
public class AggregateRuleTests
{
    static string Fixture(string name) => Path.Combine(TestPaths.Fixtures, name);

    /// <summary>Every row is one diagnostic of the fixture: its code, position (line, column) and exact message. The
    /// fixture's expected.txt (checked by ModelLoaderTests) pins the full set.</summary>
    [Theory]
    [InlineData("agg-approval-on-child", "customers.app.yaml", 32, 3, Codes.ChildEntityMisuse, "'CustomerAddress' is a child of Customer; child entities are reached through their root 'Customer'")]
    [InlineData("agg-approval-on-child", "customers.app.yaml", 33, 12, Codes.MoveWithoutCommand, "no command makes the move Home → Office of 'CustomerAddress.kind'; add a command with on: CustomerAddress and transition: { from: Home, to: Office }, or remove the move")]
    [InlineData("agg-approval-on-child", "customers.app.yaml", 40, 9, Codes.ChildEntityMisuse, "'CustomerAddress' is a child of Customer; child entities are reached through their root 'Customer'")]
    [InlineData("agg-approval-on-child", "customers.app.yaml", 44, 17, Codes.ApprovalCompletion, "approval 'AddressApproval' onApproved must target a command on the same entity 'Customers.CustomerAddress'")]
    [InlineData("agg-approval-on-child", "customers.app.yaml", 45, 17, Codes.ApprovalCompletion, "approval 'AddressApproval' onRejected must target a command on the same entity 'Customers.CustomerAddress'")]
    [InlineData("agg-child-aggregate-flag", "customers.app.yaml", 29, 5, Codes.ChildCollectionInvalid, "child entity 'CustomerAddress' cannot own children")]
    [InlineData("agg-child-not-an-entity", "customers.app.yaml", 22, 28, Codes.ChildCollectionInvalid, "child 'AllCustomers' must be an entity of feature Customers")]
    [InlineData("agg-child-other-feature", "customers.app.yaml", 22, 28, Codes.ChildCollectionInvalid, "child 'Sales.Order' must be an entity of feature Customers")]
    [InlineData("agg-child-owner-field", "customers.app.yaml", 29, 7, Codes.ChildCollectionInvalid, "'CustomerAddress' declares field 'customer', which is its owner field")]
    [InlineData("agg-child-readonlywhen", "customers.app.yaml", 25, 5, Codes.ChildEntityMisuse, "'CustomerAddress' is a child of Customer; child entities are reached through their root 'Customer'")]
    [InlineData("agg-child-same-root-twice", "customers.app.yaml", 23, 28, Codes.ChildCollectionInvalid, "'CustomerAddress' is already the child of Customer.also")]
    [InlineData("agg-child-two-collections", "customers.app.yaml", 35, 15, Codes.ChildCollectionInvalid, "'CustomerAddress' is already the child of Customer.addresses")]
    [InlineData("agg-child-unknown", "customers.app.yaml", 22, 28, Codes.ChildCollectionInvalid, "child 'Adress' must be an entity of feature Customers")]
    [InlineData("agg-children-without-aggregate", "customers.app.yaml", 20, 5, Codes.ChildCollectionInvalid, "'Customer' declares children and needs aggregate: true")]
    [InlineData("agg-collection-field-clash", "customers.app.yaml", 23, 7, Codes.ChildCollectionInvalid, "collection 'addresses' of 'Customer' is named like its field 'addresses'; give the collection another name")]
    [InlineData("agg-collection-readonlywhen-misspelt", "customers.app.yaml", 22, 61, Codes.QueryPathUnresolved, "collection 'addresses' of entity 'Customer' readonlyWhen uses 'statuss', but entity 'Customer' has no field 'statuss'; did you mean 'status'?")]
    [InlineData("agg-collection-readonlywhen-unknown-value", "customers.app.yaml", 22, 69, Codes.ConditionValue, "collection 'addresses' of entity 'Customer' readonlyWhen compares 'status' with 'Locked', which is not one of its values: Active, Blocked; did you mean 'Blocked'?")]
    [InlineData("agg-command-on-child", "customers.app.yaml", 42, 9, Codes.ChildEntityMisuse, "'CustomerAddress' is a child of Customer; child entities are reached through their root 'Customer'")]
    [InlineData("agg-input-ref-to-child", "customers.app.yaml", 39, 79, Codes.ChildEntityMisuse, "'CustomerAddress' is a child of Customer; child entities are reached through their root 'Customer'")]
    [InlineData("agg-nested-children", "customers.app.yaml", 30, 5, Codes.ChildCollectionInvalid, "child entity 'CustomerAddress' cannot own children")]
    [InlineData("agg-owner-column-clash", "customers.app.yaml", 29, 7, Codes.StorageCollision, "field 'customerId' maps to column 'customer_id', which field 'customer' already uses; rename one of them")]
    [InlineData("agg-permission-on-child", "customers.app.yaml", 47, 3, Codes.ChildEntityMisuse, "'CustomerAddress' is a child of Customer; child entities are reached through their root 'Customer'")]
    [InlineData("agg-ref-to-child", "customers.app.yaml", 32, 20, Codes.ChildEntityMisuse, "'CustomerAddress' is a child of Customer; child entities are reached through their root 'Customer'")]
    [InlineData("agg-state-machine-on-child", "customers.app.yaml", 32, 3, Codes.ChildEntityMisuse, "'CustomerAddress' is a child of Customer; child entities are reached through their root 'Customer'")]
    [InlineData("agg-state-machine-on-child", "customers.app.yaml", 33, 12, Codes.MoveWithoutCommand, "no command makes the move Home → Office of 'CustomerAddress.kind'; add a command with on: CustomerAddress and transition: { from: Home, to: Office }, or remove the move")]
    [InlineData("agg-ui-form-on-child", "customers.ui.yaml", 5, 15, Codes.UiChildEntity, "'CustomerAddress' is a child of Customer and has no pages; show its collection on Customer's pages")]
    [InlineData("agg-ui-nav-child", "customers.ui.yaml", 3, 23, Codes.UiChildEntity, "'CustomerAddress' is a child of Customer and has no pages; show its collection on Customer's pages")]
    [InlineData("agg-ui-nav-child", "customers.ui.yaml", 3, 48, Codes.UiChildEntity, "'CustomerAddress' is a child of Customer and has no pages; show its collection on Customer's pages")]
    [InlineData("agg-ui-nav-child", "customers.ui.yaml", 3, 79, Codes.UiChildEntity, "'CustomerAddress' is a child of Customer and has no pages; show its collection on Customer's pages")]
    [InlineData("agg-ui-page-on-child", "customers.ui.yaml", 2, 3, Codes.UiChildEntity, "'CustomerAddress' is a child of Customer and has no pages; show its collection on Customer's pages")]
    public void Fixture_reports_the_diagnostic(string fixture, string file, int line, int col, string code, string message)
    {
        var found = ModelLoader.Load(Fixture(fixture)).Diagnostics.Where(d => d.Code == code && d.Line == line && d.Col == col).ToList();
        var d = Assert.Single(found);
        Assert.Equal(Severity.Error, d.Severity);
        Assert.EndsWith(file, d.File);
        Assert.Equal(message, d.Message);
    }

    /// <summary>The builder throws on input these rules must catch; with the rules' errors it is never reached and
    /// returns the diagnostics instead.</summary>
    [Theory]
    [InlineData("agg-approval-on-child")]
    [InlineData("agg-child-aggregate-flag")]
    [InlineData("agg-child-not-an-entity")]
    [InlineData("agg-child-other-feature")]
    [InlineData("agg-child-owner-field")]
    [InlineData("agg-child-readonlywhen")]
    [InlineData("agg-child-same-root-twice")]
    [InlineData("agg-child-two-collections")]
    [InlineData("agg-child-unknown")]
    [InlineData("agg-children-without-aggregate")]
    [InlineData("agg-collection-readonlywhen-misspelt")]
    [InlineData("agg-collection-readonlywhen-unknown-value")]
    [InlineData("agg-command-on-child")]
    [InlineData("agg-input-ref-to-child")]
    [InlineData("agg-nested-children")]
    [InlineData("agg-owner-column-clash")]
    [InlineData("agg-permission-on-child")]
    [InlineData("agg-ref-to-child")]
    [InlineData("agg-state-machine-on-child")]
    [InlineData("agg-ui-form-on-child")]
    [InlineData("agg-ui-nav-child")]
    [InlineData("agg-ui-page-on-child")]
    public void Builder_returns_the_diagnostics_without_throwing(string fixture)
    {
        var build = MetamodelBuilder.Build(Fixture(fixture));
        Assert.Null(build.Model);
        Assert.Contains(build.Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void Misspelt_collection_path_suggests_the_field()
    {
        var d = Assert.Single(ModelLoader.Load(Fixture("agg-collection-readonlywhen-misspelt")).Diagnostics);
        Assert.Equal(Codes.QueryPathUnresolved, d.Code);
        Assert.EndsWith("did you mean 'status'?", d.Message);
    }

    [Fact]
    public void A_ui_file_naming_a_root_still_loads_and_builds()
    {
        var build = MetamodelBuilder.Build(Fixture("agg-ui-root-valid"));
        Assert.DoesNotContain(build.Diagnostics, d => d.Severity == Severity.Error);
        Assert.NotNull(build.Model!.FindEntity("Customers.Customer"));
    }

    [Fact]
    public void Customers_valid_children_load_clean()
    {
        var build = MetamodelBuilder.Build(Fixture("customers-valid"));
        Assert.Empty(build.Diagnostics);
        Assert.True(build.Model!.FindEntity("Customers.CustomerAddress")!.IsChild);
    }
}
