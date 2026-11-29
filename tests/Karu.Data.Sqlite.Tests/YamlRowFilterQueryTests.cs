using System.Data.Common;
using System.Text.Json;
using Karu.Data.Dialect;
using Karu.Data.Jobs;
using Karu.Data.Query;
using Karu.Data.Records;
using Karu.Data.RowFilters;
using Karu.Data.Schema;
using Karu.Metamodel;

namespace Karu.Data.Sqlite.Tests;

/// <summary>
/// add-yaml-row-filters group 1, row-filters "YAML row filters on reads and writes", data part, SQLite: a code-built model
/// whose entities carry a <see cref="RowFilterDef"/> (what the builder makes of <c>rowFilter: { where, staff }</c>) and a
/// <see cref="RecordService"/> without any extension invoker. The PostgreSQL project's YamlRowFilterQueryTests runs the same
/// model, data and expectations; keep the two in step.
/// </summary>
public class YamlRowFilterQueryTests : IDisposable
{
    private readonly TestSupport.TempDb _db = new();
    private readonly RecordService _service;

    public YamlRowFilterQueryTests()
    {
        using (var c = _db.Open())
            foreach (var e in YamlRowFilterShop.Entities)
                TestSupport.Exec(c, string.Join("\n", SchemaOperation.ForNewEntity(e).Select(_db.Provider.Ddl.Render)));
        _service = new RecordService(_db.Provider, YamlRowFilterShop.Model);
    }

    public void Dispose() => _db.Dispose();

    private YamlRowFilterShop.Data D => new(_service, _db.Provider, _db.Open);

    [Fact] public void A_customer_sees_the_active_products_on_every_read_path() => YamlRowFilterShop.Customer_sees_active_products(D);
    [Fact] public void Staff_and_the_job_caller_see_every_product() => YamlRowFilterShop.Staff_sees_every_product(D);
    [Fact] public void A_role_claim_named_System_and_the_unrestricted_caller_are_filtered() => YamlRowFilterShop.System_claim_and_unrestricted_are_filtered(D);
    [Fact] public void The_source_needs_no_invoker_and_returns_the_condition_or_nothing() => YamlRowFilterShop.No_invoker_needed(D);
    [Fact] public void Ownership_and_the_YAML_filter_are_ANDed() => YamlRowFilterShop.Ownership_and_filter_are_ANDed(D);
}

/// <summary>The fixture model, data and expectations of the YAML row filter parity tests (copied in the other provider's
/// project; keep the two in step).</summary>
internal static class YamlRowFilterShop
{
    internal sealed record Data(RecordService Service, IDialectProvider Provider, Func<DbConnection> Open);

    private static FieldDef F(string entity, string name, FieldType type, bool required = false, bool unique = false,
        IReadOnlyList<string>? values = null, bool readOnly = false) =>
        new(name, type, Naming.Column(name), Label.ForField("yrf", entity, name), required: required, unique: unique,
            enumValues: values, precision: 12, scale: 2, readOnly: readOnly);

    private static readonly string[] Statuses = ["Draft", "Active", "Discontinued"];
    private static readonly string[] Staff = ["CatalogueManager", "Admin"];
    private static readonly ConditionDef Active = new CondCompare("status", CondOp.Eq, "Active");

    public static readonly EntityDef Product = new("yrf", "Product",
    [
        F("Product", "sku", FieldType.String, required: true, unique: true),
        F("Product", "name", FieldType.String, required: true),
        F("Product", "status", FieldType.Enum, required: true, values: Statuses),
    ]) { RowFilterWhere = new RowFilterDef(Active, Staff) };

    /// <summary>Owned by <c>owner</c> (staff Support) and filtered by the YAML filter (staff Admin, not Support).</summary>
    public static readonly EntityDef Ticket = new("yrf", "Ticket",
    [
        F("Ticket", "title", FieldType.String, required: true, unique: true),
        F("Ticket", "owner", FieldType.String, readOnly: true),
        F("Ticket", "status", FieldType.Enum, required: true, values: Statuses),
    ])
    {
        Ownership = new OwnershipDef("owner", null, ["Support"]),
        RowFilterWhere = new RowFilterDef(Active, ["Admin"]),
    };

    public static EntityDef[] Entities => [Product, Ticket];

    private static readonly string[] Select = ["sku", "name", "status"];
    public static readonly QueryDef AllProducts = new("AllProducts", "yrf", "Yrf.Product", Select, null, [new OrderDef("sku")]);

    public static readonly AppModel Model = new("yrf", "Yrf",
        [new FeatureDef("yrf", "Yrf", [Product, Ticket], [AllProducts])],
        new DataSourceDef("default", "sqlite", null));

    private static Caller Who(string name, params string[] roles) => new(name, new HashSet<string>(roles));

    private static readonly Caller Customer = Who("ann", "Customer");
    private static readonly Caller Manager = Who("max", "CatalogueManager");
    private static readonly Caller Admin = Who("ada", "Admin");

    private static long Create(Data d, EntityDef entity, object body, Caller? caller = null)
    {
        var r = d.Service.Create(entity, JsonSerializer.SerializeToElement(body), caller);
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        return (long)r.Record!["id"]!;
    }

    private static (long Draft, long Active1, long Active2) SeedProducts(Data d) =>
        (Create(d, Product, new { sku = "DRAFT-1", name = "Draft one", status = "Draft" }),
            Create(d, Product, new { sku = "ACT-1", name = "Active one", status = "Active" }),
            Create(d, Product, new { sku = "ACT-2", name = "Active two", status = "Active" }));

    private static string[] Skus(ListResult r) => [.. r.Items.Select(i => (string)i["sku"]!)];

    private static string[] Skus(QueryResult r) => [.. r.Items.Select(i => (string)i["sku"]!)];

    private static void AssertSees(Data d, Caller caller, long draft, long active, params string[] skus)
    {
        var list = d.Service.List(Product, new ListRequest(Sort: "sku"), caller);
        Assert.Equal(skus, Skus(list));
        Assert.Equal(skus.Length, list.Total);

        var named = d.Service.Query(AllProducts, new ListRequest(), caller);
        Assert.Equal(skus, Skus(named));
        Assert.Equal(skus.Length, named.Total);

        var lookup = d.Service.Lookup(Product, null, "100", caller);
        Assert.Equal(skus.Length, lookup.Total);
        Assert.Equal(skus.Length, lookup.Items.Count);

        Assert.Equal(skus.Contains("DRAFT-1"), d.Service.Get(Product, draft, caller) is not null);
        Assert.NotNull(d.Service.Get(Product, active, caller));
    }

    /// <summary>One Draft and two Active products: a Customer's list, named query and lookup hold the two Active ones with
    /// total 2, and the Draft one by id is not found.</summary>
    public static void Customer_sees_active_products(Data d)
    {
        var (draft, active, _) = SeedProducts(d);
        AssertSees(d, Customer, draft, active, "ACT-1", "ACT-2");
        Assert.Equal(["ACT-1", "ACT-2", "DRAFT-1"], Skus(d.Service.List(Product, new ListRequest(Sort: "sku"))));   // unfiltered platform read
    }

    /// <summary>The staff roles and the platform job caller see all three; a caller with a staff role among others too.</summary>
    public static void Staff_sees_every_product(Data d)
    {
        var (draft, active, _) = SeedProducts(d);
        string[] all = ["ACT-1", "ACT-2", "DRAFT-1"];
        AssertSees(d, Manager, draft, active, all);
        AssertSees(d, Admin, draft, active, all);
        AssertSees(d, Who("both", "Customer", "Admin"), draft, active, all);
        AssertSees(d, PlatformJobContext.JobCaller, draft, active, all);
    }

    /// <summary>Only the platform job caller object is the platform: a role claim named System, however it is spelt, is not,
    /// and <see cref="Caller.Unrestricted"/> (no roles) is filtered like any caller without a staff role.</summary>
    public static void System_claim_and_unrestricted_are_filtered(Data d)
    {
        var (draft, active, _) = SeedProducts(d);
        AssertSees(d, new Caller(null, new HashSet<string> { "System" }), draft, active, "ACT-1", "ACT-2");
        AssertSees(d, Who("System", "System"), draft, active, "ACT-1", "ACT-2");
        AssertSees(d, Caller.Unrestricted, draft, active, "ACT-1", "ACT-2");
    }

    /// <summary>A source without an invoker returns the YAML condition for a non-staff caller and nothing for staff; it is
    /// the entity's condition itself, so the SQL is the same as for any condition.</summary>
    public static void No_invoker_needed(Data d)
    {
        var source = new RowFilterSource(Model, null);
        Assert.Same(Active, source.For(Product, Customer));
        Assert.Null(source.For(Product, Manager));
        Assert.Null(source.For(Product, PlatformJobContext.JobCaller));
        Assert.Null(source.For(YamlRowFilterShopNoFilter, Customer));
    }

    private static readonly EntityDef YamlRowFilterShopNoFilter = new("yrf", "Plain", [F("Plain", "name", FieldType.String)]);

    /// <summary>Ownership and the YAML filter on one entity: a non-staff owner sees only own Active records; the ownership
    /// staff (Support) are still filtered by the YAML condition, the filter's staff (Admin) still only own records, and a
    /// caller who is staff of both sees all.</summary>
    public static void Ownership_and_filter_are_ANDed(Data d)
    {
        var ann = Who("ann", "Customer");
        var bob = Who("bob", "Customer");
        Create(d, Ticket, new { title = "ann-draft", status = "Draft" }, ann);
        Create(d, Ticket, new { title = "ann-active", status = "Active" }, ann);
        Create(d, Ticket, new { title = "bob-draft", status = "Draft" }, bob);
        Create(d, Ticket, new { title = "bob-active", status = "Active" }, bob);

        string[] AllTitles = ["ann-active", "ann-draft", "bob-active", "bob-draft"];
        string[] Titles(Caller caller) => [.. d.Service.List(Ticket, new ListRequest(Sort: "title"), caller).Items.Select(i => (string)i["title"]!)];

        Assert.Equal(["ann-active"], Titles(ann));
        Assert.Equal(["bob-active"], Titles(bob));
        Assert.Equal(["ann-active", "bob-active"], Titles(Who("sue", "Support")));                 // ownership staff, filtered by the YAML condition
        Assert.Empty(Titles(Who("ada", "Admin")));                                             // YAML staff, owns nothing
        Assert.Equal(AllTitles, Titles(Who("all", "Support", "Admin")));
        Assert.Equal(AllTitles, Titles(PlatformJobContext.JobCaller));

        var all = new RowFilterSource(Model, null).For(Ticket, ann);
        var both = Assert.IsType<CondAll>(all);
        Assert.Equal(new CondCompare("owner", CondOp.Eq, "ann"), both.Items[0]);
        Assert.Same(Active, both.Items[1]);
    }
}
