namespace Karu.Runtime.Tests;

/// <summary>
/// Add-children-and-value-objects group 6.2 (aggregates "Soft-delete cascade": "Delete a customer") over
/// fixtures/customers-aggregate on either provider, as the Admin dev user (the fixture lets only Admin delete customers).
/// "Cascade rolls back" and "Product referenced by a line" run on code-built models in Karu.Data.Sqlite.Tests and
/// Karu.Data.PostgreSql.Tests (AggregateCascadeTests); "Brand in use" stays in their DeleteTests.
/// </summary>
internal static class AggregateDeleteCases
{
    private const string Customers = "/api/data/customers/Customer";
    private const string Suppliers = "/api/data/procurement/Supplier";
    private const string Admin = "admin.dev";

    private static string Stamp(AggregateHarness h, string table, long id) =>
        h.Strings($"SELECT CAST(deleted_at AS TEXT) FROM {table} WHERE id = {id}").Single();

    /// <summary>"Delete a customer": 204, the customer and both live addresses share one `deleted_at`, an address removed
    /// earlier keeps its own, another customer's addresses are untouched, and a read is 404.</summary>
    public static Task DeleteACustomer(bool postgres) => AggregateApiCases.Run(postgres, async h =>
    {
        var created = await h.Post("create", Customers, AggregateApiCases.Customer("C-4", "Acme",
            AggregateApiCases.Item("Home"), AggregateApiCases.Item("Office"), AggregateApiCases.Item("Depot")));
        Assert.Equal(201, created.Status);
        var ids = created.Ids();
        var other = await h.Post("other", Customers, AggregateApiCases.Customer("C-5", "Beta", AggregateApiCases.Item("Elsewhere")));
        Assert.Equal(201, other.Status);

        // Depot leaves first: soft-deleted by a PUT, with its own timestamp.
        var shrunk = await h.Put("shrink", $"{Customers}/{created.Id}", AggregateApiCases.Customer("C-4", "Acme",
            AggregateApiCases.Item("Home", id: ids[0]), AggregateApiCases.Item("Office", id: ids[1])));
        Assert.Equal(200, shrunk.Status);
        var depotBefore = Stamp(h, "customers_customer_address", ids[2]);
        Assert.NotNull(depotBefore);
        await Task.Delay(20);

        var deleted = await h.Send("delete", "DELETE", $"{Customers}/{created.Id}");
        Assert.Equal(204, deleted.Status);

        var root = Stamp(h, "customers_customer", created.Id);
        Assert.NotNull(root);
        Assert.Equal(2, h.Count($"SELECT count(*) FROM customers_customer_address WHERE customer_id = {created.Id} " +
            $"AND deleted_at = (SELECT deleted_at FROM customers_customer WHERE id = {created.Id})"));
        Assert.Equal(0, h.Count($"SELECT count(*) FROM customers_customer_address WHERE customer_id = {created.Id} AND deleted_at IS NULL"));
        Assert.Equal(depotBefore, Stamp(h, "customers_customer_address", ids[2]));
        Assert.NotEqual(root, depotBefore);
        Assert.Equal(1, h.Count($"SELECT count(*) FROM customers_customer_address WHERE customer_id = {other.Id} AND deleted_at IS NULL"));
        Assert.Equal(0, h.Count($"SELECT count(*) FROM customers_customer WHERE id = {other.Id} AND deleted_at IS NOT NULL"));

        Assert.Equal(404, (await h.Get("read", $"{Customers}/{created.Id}")).Status);
        Assert.Equal(404, (await h.Send("again", "DELETE", $"{Customers}/{created.Id}")).Status);
        Assert.Equal(["Elsewhere"], (await h.Get("otherRead", $"{Customers}/{other.Id}")).Labels());
    }, Admin);

    /// <summary>A customer without addresses deletes as before, and a supplier's contacts cascade the same way.</summary>
    public static Task DeleteWithoutChildrenAndOtherRoot(bool postgres) => AggregateApiCases.Run(postgres, async h =>
    {
        var bare = await h.Post("bare", Customers, AggregateApiCases.Customer("C-1", "Bare", null));
        Assert.Equal(201, bare.Status);
        Assert.Equal(204, (await h.Send("deleteBare", "DELETE", $"{Customers}/{bare.Id}")).Status);

        var supplier = await h.Post("supplier", Suppliers, AggregateApiCases.Supplier("Fabrikam",
            AggregateApiCases.Contact("A"), AggregateApiCases.Contact("B")));
        Assert.Equal(201, supplier.Status);
        Assert.Equal(204, (await h.Send("deleteSupplier", "DELETE", $"{Suppliers}/{supplier.Id}")).Status);
        Assert.Equal(0, h.Count($"SELECT count(*) FROM procurement_supplier_contact WHERE deleted_at IS NULL"));
        Assert.Equal(2, h.Count($"SELECT count(*) FROM procurement_supplier_contact WHERE deleted_at = " +
            $"(SELECT deleted_at FROM procurement_supplier WHERE id = {supplier.Id})"));
    }, Admin);
}

/// <summary>Group 6.2 on SQLite.</summary>
public sealed class AggregateDeleteApiTests
{
    [Fact] public Task Delete_a_customer() => AggregateDeleteCases.DeleteACustomer(false);
    [Fact] public Task Delete_without_children_and_another_root() => AggregateDeleteCases.DeleteWithoutChildrenAndOtherRoot(false);
}

/// <summary>Group 6.2 on PostgreSQL: the same cases.</summary>
public sealed class PostgresAggregateDeleteApiTests
{
    [PostgresFact] public Task Delete_a_customer() => AggregateDeleteCases.DeleteACustomer(true);
    [PostgresFact] public Task Delete_without_children_and_another_root() => AggregateDeleteCases.DeleteWithoutChildrenAndOtherRoot(true);
}
