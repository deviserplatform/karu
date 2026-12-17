using System.Data.SqlTypes;
using Karu.Data.Query;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using Record = Karu.Data.Records.Record;

namespace Karu.Data.SqlServer.Tests;

/// <summary>add-record-keys and add-composite-keys on SQL Server (design D8, F11): create, read, update and delete of managed entities
/// with uuid, string and composite keys through the record service, and a list ordered by a uuid key in SQL Server's byte order.</summary>
public class DeclaredKeyTests
{
    private static readonly EntityDef Shipper = G5Models.Shipper();
    private static readonly EntityDef Carrier = G5Models.Carrier();
    private static readonly EntityDef Territory = G5Models.Territory();
    private static readonly EntityDef Code = G5Models.Code();
    private static readonly EntityDef Brand = G5Models.Brand();
    private static readonly EntityDef OrderLine = G5Models.OrderLine();

    private static RecordService Setup(TestDb db)
    {
        using (var c = db.Open()) G5Models.CreateTables(db.Provider, c, Shipper, Carrier, Territory, Code, Brand, OrderLine);
        return new RecordService(db.Provider, G5Models.Model(Shipper, Carrier, Territory, Code, Brand, OrderLine));
    }

    [DbFact]
    public void Uuid_key_from_the_database_default_is_created_read_updated_and_deleted()
    {
        using var db = new TestDb();
        var service = Setup(db);
        var created = service.Create(Shipper, G5Models.Body(("name", "Speedy Express")));
        Assert.True(created.IsValid, string.Join("; ", created.Errors));
        var text = Assert.IsType<string>(created.Record!["id"]);
        Assert.Matches("^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$", text);
        var key = RecordKey.Of(Guid.Parse(text));

        Assert.Equal("Speedy Express", service.Get(Shipper, key)!["name"]);
        Assert.Equal(text, service.Get(Shipper, key)!["id"]);
        var updated = service.Update(Shipper, key, G5Models.Body(("name", "Speedy Express Ltd")));
        Assert.True(updated.IsValid, string.Join("; ", updated.Errors));
        Assert.Equal("Speedy Express Ltd", service.Get(Shipper, key)!["name"]);
        Assert.True(service.Delete(Shipper, key).IsDeleted);
        Assert.Null(service.Get(Shipper, key));
        Assert.Equal(DeleteStatus.Missing, service.Delete(Shipper, key).Status);
        Assert.True(service.Update(Shipper, key, G5Models.Body(("name", "Gone"))).NotFound);
        Assert.Empty(service.List(Shipper, new ListRequest()).Items);
    }

    [DbFact]
    public void Two_generated_uuid_keys_differ()
    {
        using var db = new TestDb();
        var service = Setup(db);
        var first = service.Create(Shipper, G5Models.Body(("name", "A"))).Record!["id"];
        var second = service.Create(Shipper, G5Models.Body(("name", "B"))).Record!["id"];
        Assert.NotEqual(first, second);
        Assert.Equal(2, service.List(Shipper, new ListRequest()).Total);
    }

    [DbFact]
    public void Assigned_uuid_key_is_the_submitted_one_and_an_upper_case_one_is_refused()
    {
        using var db = new TestDb();
        var service = Setup(db);
        const string id = "0b7e5c2a-1d3f-4a6b-8c9d-0e1f2a3b4c5d";
        Assert.Equal("type", Assert.Single(service.Create(Carrier, G5Models.Body(("id", id.ToUpperInvariant()), ("name", "Speedy"))).Errors).Code);
        var created = service.Create(Carrier, G5Models.Body(("id", id), ("name", "Speedy")));
        Assert.True(created.IsValid, string.Join("; ", created.Errors));
        Assert.Equal(id, created.Record!["id"]);
        Assert.Equal("Speedy", service.Get(Carrier, RecordKey.Of(Guid.Parse(id)))!["name"]);
        Assert.Equal("unique", Assert.Single(service.Create(Carrier, G5Models.Body(("id", id), ("name", "Again"))).Errors).Code);
    }

    [DbFact]
    public void String_key_is_created_read_updated_and_deleted_with_its_exact_text()
    {
        using var db = new TestDb();
        var service = Setup(db);
        const string id = "EU/WEST,2";
        var created = service.Create(Territory, G5Models.Body(("id", id), ("name", "West")));
        Assert.True(created.IsValid, string.Join("; ", created.Errors));
        Assert.Equal(id, created.Record!["id"]);
        var key = RecordKey.Of(id);
        Assert.Equal("West", service.Get(Territory, key)!["name"]);
        Assert.Null(service.Get(Territory, RecordKey.Of("eu/west,2")));
        Assert.True(service.Update(Territory, key, G5Models.Body(("name", "West 2"))).IsValid);
        Assert.Equal("West 2", service.Get(Territory, key)!["name"]);
        Assert.True(service.Delete(Territory, key).IsDeleted);
        Assert.Null(service.Get(Territory, key));
        // A soft-deleted key is still taken.
        var again = service.Create(Territory, G5Models.Body(("id", id), ("name", "Again")));
        Assert.Equal("id", Assert.Single(again.Errors).Field);
        Assert.Equal("unique", again.Errors[0].Code);
    }

    [DbFact]
    public void Integer_key_given_by_the_caller_round_trips()
    {
        using var db = new TestDb();
        var service = Setup(db);
        var created = service.Create(Code, G5Models.Body(("id", 4711), ("name", "Code")));
        Assert.True(created.IsValid, string.Join("; ", created.Errors));
        Assert.Equal(4711L, created.Record!["id"]);
        Assert.Equal("Code", service.Get(Code, RecordKey.Of(4711L))!["name"]);
        Assert.True(service.Delete(Code, RecordKey.Of(4711L)).IsDeleted);
    }

    [DbFact]
    public void Composite_key_is_created_read_updated_and_deleted_and_its_duplicate_is_refused()
    {
        using var db = new TestDb();
        var service = Setup(db);
        var brand = (long)service.Create(Brand, G5Models.Body(("name", "Acme"))).Record!["id"]!;
        var created = service.Create(OrderLine, G5Models.Body(("order", brand), ("product", 11), ("quantity", 5)));
        Assert.True(created.IsValid, string.Join("; ", created.Errors));
        var key = RecordKey.Of(brand, 11L);

        Assert.Equal(5, service.Get(OrderLine, key)!["quantity"]);
        var duplicate = service.Create(OrderLine, G5Models.Body(("order", brand), ("product", 11), ("quantity", 6)));
        Assert.Equal("product", Assert.Single(duplicate.Errors).Field);
        Assert.Equal("unique", duplicate.Errors[0].Code);
        Assert.True(service.Create(OrderLine, G5Models.Body(("order", brand), ("product", 12), ("quantity", 6))).IsValid);

        Assert.True(service.Update(OrderLine, key, G5Models.Body(("quantity", 9))).IsValid);
        Assert.Equal(9, service.Get(OrderLine, key)!["quantity"]);
        Assert.Equal(2, service.List(OrderLine, new ListRequest()).Total);
        Assert.True(service.Delete(OrderLine, key).IsDeleted);
        Assert.Null(service.Get(OrderLine, key));
        Assert.Equal(DeleteStatus.Missing, service.Delete(OrderLine, key).Status);
        Assert.True(service.Update(OrderLine, key, G5Models.Body(("quantity", 1))).NotFound);
        Assert.Equal(1, service.List(OrderLine, new ListRequest()).Total);
    }

    [DbFact]
    public void Composite_key_with_an_unknown_reference_is_refused_without_a_database_error()
    {
        using var db = new TestDb();
        var service = Setup(db);
        var created = service.Create(OrderLine, G5Models.Body(("order", 99999), ("product", 1), ("quantity", 1)));
        Assert.False(created.IsValid);
        Assert.Equal("order", created.Errors[0].Field);
    }

    private static readonly Guid[] Ids =
    [
        Guid.Parse("00000000-0000-0000-0000-000000000002"),
        Guid.Parse("ffffffff-ffff-ffff-ffff-000000000001"),
        Guid.Parse("11111111-1111-1111-1111-000000000003"),
        Guid.Parse("7a000000-0000-0000-0000-000000000000"),
    ];

    private static List<string> Listed(RecordService service, string dir) =>
        service.List(Carrier, new ListRequest(Sort: "id", Dir: dir)).Items.Select(r => (string)r["id"]!).ToList();

    [DbFact]
    public void A_list_ordered_by_a_uuid_key_follows_SQL_Servers_byte_order_not_the_text_order()
    {
        using var db = new TestDb();
        var service = Setup(db);
        foreach (var id in Ids) Assert.True(service.Create(Carrier, G5Models.Body(("id", id.ToString()), ("name", "c" + id.ToString("N")[..4]))).IsValid);

        // SQL Server compares a uniqueidentifier by its last six bytes first, then the rest right to left in groups; SqlGuid does the same.
        var expected = Ids.OrderBy(g => new SqlGuid(g)).Select(g => g.ToString()).ToList();
        var textOrder = Ids.Select(g => g.ToString()).Order(StringComparer.Ordinal).ToList();
        Assert.NotEqual(textOrder, expected); // the test is only meaningful when the two orders differ

        Assert.Equal(expected, Listed(service, "asc"));
        Assert.Equal(Enumerable.Reverse(expected).ToList(), Listed(service, "desc"));
        // The smallest last six bytes come first, whatever the first bytes are.
        Assert.Equal(["7a000000-0000-0000-0000-000000000000", "ffffffff-ffff-ffff-ffff-000000000001"], expected.Take(2));
        Assert.Equal("00000000-0000-0000-0000-000000000002", expected[2]);
    }
}
