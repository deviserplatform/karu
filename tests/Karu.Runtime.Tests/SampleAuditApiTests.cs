namespace Karu.Runtime.Tests;

/// <summary>
/// add-conditions-audit-row-filter group 12.2 on the real sample: audit-trail "Create a product", "Command", "Subscriber
/// write", "Approval completion" and "Refused update", on SQLite and PostgreSQL. Actors follow the wave 4 rule: manager.dev's
/// own writes and its command's subscriber writes are <c>User</c> with its id, the approval completion is <c>System</c>
/// with the deciding user's id.
/// </summary>
internal static class SampleAuditCases
{
    private const string ManagerId = "(SELECT id FROM karu_user WHERE subject = 'dev:manager.dev')";

    private static string EntryOf(string entity, long record, int nth = 1) =>
        $"SELECT e.id FROM karu_audit_entry e JOIN karu_entity_type t ON t.id = e.entity_type_id WHERE t.qualified_name = '{entity}' AND e.record_key = '{record}' ORDER BY e.id LIMIT 1 OFFSET {nth - 1}";

    private static List<string> ChangesOf(SampleCustomerHarness h, string entity, long record, int nth = 1) =>
        h.Strings($"SELECT c.field_name || ': ' || COALESCE(c.old_value, 'null') || ' -> ' || COALESCE(c.new_value, 'null') FROM karu_audit_change c WHERE c.entry_id = ({EntryOf(entity, record, nth)}) ORDER BY c.id");

    public static Task Trail(bool postgres) => SampleApi.Run(postgres, async h =>
    {
        var manager = await h.Client(TestSupport.Manager);
        var refs = await SampleApi.Refs(manager);

        // "Create a product": one User entry with manager.dev's id, a change per field with a value
        var product = await SampleApi.CreateProduct(manager, refs, "AU-1", "Lamp", "100.00");
        Assert.Equal(1, h.Count($"SELECT count(*) FROM karu_audit_entry e JOIN karu_entity_type t ON t.id = e.entity_type_id WHERE t.qualified_name = 'Catalogue.Product' AND e.record_key = '{product}' AND e.action = 'Created' AND e.command_name IS NULL AND e.actor_kind = 'User' AND e.actor_id = {ManagerId} AND e.cause_entry_id IS NULL"));
        Assert.Equal(
        [
            "sku: null -> \"AU-1\"", "name: null -> \"Lamp\"", $"brand: null -> {refs.Brand}", $"category: null -> {refs.Category}", "price: null -> \"100.00\"",
            "warrantyMonths: null -> 12", "status: null -> \"Draft\"", "premium: null -> false",
        ], ChangesOf(h, "Catalogue.Product", product));

        // "Approval completion": PublishProduct runs as System with the final deciding user's id, caused by nothing
        var publication = await SampleApprovalSupport.Publish(manager, product, "Ship it");
        var decidingId = $"(SELECT id FROM karu_user WHERE subject = '{publication.DecidingSubject}')";
        Assert.Equal(1, h.Count($"SELECT count(*) FROM karu_audit_entry e JOIN karu_entity_type t ON t.id = e.entity_type_id WHERE t.qualified_name = 'Catalogue.Product' AND e.record_key = '{product}' AND e.action = 'Command' AND e.command_name = 'Catalogue.PublishProduct' AND e.actor_kind = 'System' AND e.actor_id = {decidingId} AND e.cause_entry_id IS NULL"));
        Assert.Equal(["status: \"Draft\" -> \"Active\""], ChangesOf(h, "Catalogue.Product", product, 2));

        // "Refused update": a PUT of another price is 409 and writes no entry
        var before = h.Count("SELECT count(*) FROM karu_audit_entry");
        var refused = await SampleApi.Send(manager, "PUT", $"{SampleApi.Products}/{product}", SampleApi.Product(refs, "AU-1", "Lamp", "90.00"));
        Assert.Equal(409, refused.Status);
        Assert.Equal(before, h.Count("SELECT count(*) FROM karu_audit_entry"));

        // a PUT that renames the Active product records exactly that change (the price is left out and kept)
        var body = SampleApi.Product(refs, "AU-1", "Desk lamp");
        body.Remove("price");
        Assert.Equal(200, (await SampleApi.Send(manager, "PUT", $"{SampleApi.Products}/{product}", body)).Status);
        Assert.Equal(["name: \"Lamp\" -> \"Desk lamp\""], ChangesOf(h, "Catalogue.Product", product, 3));

        // "Subscriber write": RepriceProduct, then RecordPriceChange creates a PriceChange caused by the command's entry
        var reprice = await SampleApi.Send(manager, "POST", $"/api/command/catalogue/RepriceProduct/{product}", new { percent = 10 });
        Assert.Equal(200, reprice.Status);
        Assert.Equal(["price: \"100.00\" -> \"110.00\""], ChangesOf(h, "Catalogue.Product", product, 4));
        Assert.Equal(1, h.Count($"SELECT count(*) FROM karu_audit_entry e JOIN karu_entity_type t ON t.id = e.entity_type_id WHERE t.qualified_name = 'Catalogue.Product' AND e.record_key = '{product}' AND e.command_name = 'Catalogue.RepriceProduct' AND e.actor_kind = 'User' AND e.actor_id = {ManagerId}"));
        var priceChange = h.Count("SELECT id FROM catalogue_price_change");
        Assert.Equal(1, h.Count($"SELECT count(*) FROM karu_audit_entry e JOIN karu_entity_type t ON t.id = e.entity_type_id WHERE t.qualified_name = 'Catalogue.PriceChange' AND e.record_key = '{priceChange}' AND e.action = 'Created' AND e.actor_kind = 'User' AND e.actor_id = {ManagerId} AND e.cause_entry_id = ({EntryOf("Catalogue.Product", product, 4)})"));

        // "Command": DiscontinueProduct records one status change
        Assert.Equal(200, (await SampleApi.Send(manager, "POST", $"/api/command/catalogue/DiscontinueProduct/{product}")).Status);
        Assert.Equal(["status: \"Active\" -> \"Discontinued\""], ChangesOf(h, "Catalogue.Product", product, 5));
        Assert.Equal(1, h.Count($"SELECT count(*) FROM karu_audit_entry e JOIN karu_entity_type t ON t.id = e.entity_type_id WHERE t.qualified_name = 'Catalogue.Product' AND e.record_key = '{product}' AND e.action = 'Command' AND e.command_name = 'Catalogue.DiscontinueProduct' AND e.actor_kind = 'User' AND e.actor_id = {ManagerId}"));

        // a hidden Draft product is not readable by Sales and a read leaves no entry; the trail created only signed-in users
        var entries = h.Count("SELECT count(*) FROM karu_audit_entry");
        var sales = await h.Client("sales.dev");
        await SampleApi.Send(sales, "GET", SampleApi.Products);
        Assert.Equal(entries, h.Count("SELECT count(*) FROM karu_audit_entry"));
        Assert.Equal(0, h.Count("SELECT count(*) FROM karu_audit_entry WHERE actor_kind = 'Unidentified'"));
    });
}

public sealed class SampleAuditApiTests
{
    [Fact] public Task Product_trail_over_http() => SampleAuditCases.Trail(false);
}

public sealed class PostgresSampleAuditApiTests
{
    [PostgresFact] public Task Product_trail_over_http() => SampleAuditCases.Trail(true);
}
