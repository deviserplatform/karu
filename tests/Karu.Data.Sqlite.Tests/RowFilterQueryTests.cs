using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Data.Records;
using Karu.Data.RowFilters;
using Karu.Data.Schema;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Data.Sqlite.Tests;

/// <summary>
/// add-conditions-audit-row-filter D8 / row-filters "Same rows", data part, SQLite: filtered entity lists, named queries,
/// lookups and reads by id return the expected items and totals, with NULL and mixed-case values in the filtered column.
/// The PostgreSQL project's RowFilterQueryTests runs the same code-built model, data and expectations; keep the two in step.
/// </summary>
public class RowFilterQueryTests : IDisposable
{
    private readonly TestSupport.TempDb _db = new();
    private readonly RecordService _service;

    public RowFilterQueryTests()
    {
        using (var c = _db.Open())
            foreach (var e in RowFilterShop.Entities)
                TestSupport.Exec(c, string.Join("\n", SchemaOperation.ForNewEntity(e).Select(_db.Provider.Ddl.Render)));
        _service = new RecordService(_db.Provider, RowFilterShop.Model);
    }

    public void Dispose() => _db.Dispose();

    private RowFilterShop.Data D => new(_service, _db.Provider, _db.Open);

    [Fact] public void Status_ne_Draft_on_every_read_path() => RowFilterShop.Status_ne_Draft(D);
    [Fact] public void Null_and_mixed_case_values_in_the_filtered_column() => RowFilterShop.Null_and_mixed_case(D);
    [Fact] public void Reference_path_in_the_filter() => RowFilterShop.Reference_path(D);
    [Fact] public void No_restriction_and_a_filter_that_matches_nothing() => RowFilterShop.No_restriction_and_nothing(D);
    [Fact] public void Soft_deleted_rows_stay_hidden() => RowFilterShop.Soft_deleted_rows_stay_hidden(D);
    [Fact] public void The_view_and_user_filters_cannot_widen_the_row_filter() => RowFilterShop.View_cannot_widen(D);
    [Fact] public void A_filter_that_returns_an_invalid_condition_fails_before_any_read() => RowFilterShop.Invalid_filter_fails(D);
}

/// <summary>The fixture model, data and expectations of the row filter parity tests (copied in the other provider's
/// project; keep the two in step).</summary>
internal static class RowFilterShop
{
    internal sealed record Data(RecordService Service, IDialectProvider Provider, Func<DbConnection> Open);

    private const string Contract = "Rfshop.ProductsForRole";

    private static FieldDef F(string entity, string name, FieldType type, bool required = false, bool unique = false,
        IReadOnlyList<string>? values = null) =>
        new(name, type, Naming.Column(name), Label.ForField("rfshop", entity, name), required: required, unique: unique,
            enumValues: values, precision: 12, scale: 2);

    private static FieldDef Ref(string entity, string name, string target) =>
        new(name, FieldType.Ref, Naming.ReferenceColumn(name), Label.ForField("rfshop", entity, name),
            target: new ReferenceTarget("Rfshop." + target, Naming.Table("rfshop", target)));

    public static readonly EntityDef Brand = new("rfshop", "Brand", [F("Brand", "name", FieldType.String, required: true)]);
    public static readonly EntityDef Product = new("rfshop", "Product",
    [
        F("Product", "sku", FieldType.String, required: true, unique: true),
        F("Product", "name", FieldType.String, required: true),
        Ref("Product", "brand", "Brand"),
        F("Product", "status", FieldType.Enum, required: true, values: ["Draft", "Active", "Discontinued"]),
        F("Product", "tenant", FieldType.String),
    ]) { RowFilter = Contract };

    public static EntityDef[] Entities => [Brand, Product];

    private static readonly string[] Select = ["sku", "name", "brand.name", "status", "tenant"];
    public static readonly QueryDef AllProducts = new("AllProducts", "rfshop", "Rfshop.Product", Select, null, [new OrderDef("sku")]);

    public static readonly AppModel Model = new("rfshop", "Rfshop",
        [new FeatureDef("rfshop", "Rfshop", [Brand, Product], [AllProducts])],
        new DataSourceDef("default", "sqlite", null));

    private static readonly Caller Sales = new("sales.dev", new HashSet<string> { "Sales" });

    private sealed class FilterInvoker(string? condition) : IExtensionInvoker
    {
        public Task<InvocationResult> InvokeAsync(string contract, JsonElement input, CancellationToken ct = default) =>
            Task.FromResult(InvocationResult.ForRowFilter(contract, condition is null ? null : JsonDocument.Parse(condition).RootElement));
    }

    private static ConditionDef? Filter(string? conditionJson) => new RowFilterSource(Model, new FilterInvoker(conditionJson)).For(Product, Sales);

    private static long Create(Data d, EntityDef entity, object body)
    {
        var r = d.Service.Create(entity, JsonSerializer.SerializeToElement(body));
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        return (long)r.Record!["id"]!;
    }

    private static long NewBrand(Data d, string name) => Create(d, Brand, new { name });

    private static long NewProduct(Data d, string sku, string status = "Active", string? tenant = null, long? brand = null) =>
        Create(d, Product, new { sku, name = "Name " + sku, brand, status, tenant });

    /// <summary>A..H cover Draft/Active/Discontinued, NULL and mixed-case tenants, with and without a brand.</summary>
    private static (Dictionary<string, long> Ids, long Lumina) Seed(Data d)
    {
        var lumina = NewBrand(d, "Lumina");
        var sonora = NewBrand(d, "Sonora");
        var ids = new Dictionary<string, long>
        {
            ["A"] = NewProduct(d, "A", "Draft", "Acme", lumina),
            ["B"] = NewProduct(d, "B", "Active", "acme", lumina),
            ["C"] = NewProduct(d, "C", "Active", "ACME-2", sonora),
            ["D"] = NewProduct(d, "D", "Active", null, sonora),
            ["E"] = NewProduct(d, "E", "Discontinued", "Globex", null),
            ["F"] = NewProduct(d, "F", "Draft", null, null),
            ["G"] = NewProduct(d, "G", "Active", "Ünïcode", lumina),
            ["H"] = NewProduct(d, "H", "Active", "ünïcode", null),
        };
        return (ids, lumina);
    }

    private static (List<IDictionary<string, object?>> Rows, int Total, CompiledQuery Compiled) Execute(Data d, ResolvedQuery query)
    {
        var compiled = d.Provider.QueryCompiler.Compile(query);
        using var c = d.Open();
        var rows = c.Query(compiled.Data.Sql, new DynamicParameters(compiled.Data.Parameters))
            .Select(r => (IDictionary<string, object?>)r).ToList();
        var total = Convert.ToInt32(c.ExecuteScalar(compiled.Count.Sql, new DynamicParameters(compiled.Count.Parameters)), CultureInfo.InvariantCulture);
        return (rows, total, compiled);
    }

    private static List<string> Skus((List<IDictionary<string, object?>> Rows, int Total, CompiledQuery Compiled) r, Data d) =>
        r.Rows.Select(row => (string)d.Provider.Values.FromDb(r.Compiled.Select.First(f => f.Path == "sku").Field,
            r.Compiled.Values(row).First(v => v.Field.Path == "sku").Stored)!).ToList();

    /// <summary>Runs the filter on the four read paths and asserts the same skus (sorted by sku) and totals everywhere.</summary>
    private static void Check(Data d, Dictionary<string, long> ids, string? conditionJson, params string[] expected)
    {
        var filter = Filter(conditionJson);
        var values = d.Provider.Values;

        var list = QueryResolver.ListQuery(Model, Product, new ListRequest(Sort: "sku"), filter, values);
        Assert.True(list.IsValid);
        var l = Execute(d, list.Query!);
        Assert.Equal(expected, Skus(l, d));
        Assert.Equal(expected.Length, l.Total);

        var named = QueryResolver.NamedQuery(Model, AllProducts, new ListRequest(), values, filter);
        Assert.True(named.IsValid);
        var n = Execute(d, named.Query!);
        Assert.Equal(expected, Skus(n, d));
        Assert.Equal(expected.Length, n.Total);

        var lookup = QueryResolver.Lookup(Model, Product, null, "100", filter, values);
        Assert.True(lookup.IsValid);
        var k = Execute(d, lookup.Query!);
        Assert.Equal(expected.Length, k.Total);
        Assert.Equal(expected.Select(s => ids[s]).Order(), k.Rows.Select(r => Convert.ToInt64(r["c0"], CultureInfo.InvariantCulture)).Order());

        foreach (var (sku, id) in ids)
        {
            var one = Execute(d, QueryResolver.ById(Model, Product, id, filter, values));
            Assert.Equal(expected.Contains(sku) ? 1 : 0, one.Rows.Count);
            Assert.Equal(expected.Contains(sku) ? 1 : 0, one.Total);
        }
    }

    /// <summary>Sales may not see Draft products (the sample's filter).</summary>
    public static void Status_ne_Draft(Data d)
    {
        var (ids, _) = Seed(d);
        Check(d, ids, """{"field":"status","op":"ne","value":"Draft"}""", "B", "C", "D", "E", "G", "H");
    }

    /// <summary>NULL never satisfies a comparison; contains/startsWith fold ASCII letters only.</summary>
    public static void Null_and_mixed_case(Data d)
    {
        var (ids, _) = Seed(d);
        Check(d, ids, """{"field":"tenant","op":"ne","value":"Acme"}""", "B", "C", "E", "G", "H");
        Check(d, ids, """{"field":"tenant","op":"eq","value":"Acme"}""", "A");
        Check(d, ids, """{"field":"tenant","op":"startsWith","value":"ac"}""", "A", "B", "C");
        Check(d, ids, """{"field":"tenant","op":"contains","value":"ME"}""", "A", "B", "C");
        Check(d, ids, """{"field":"tenant","op":"startsWith","value":"Ü"}""", "G");
        Check(d, ids, """{"field":"tenant","op":"isNull"}""", "D", "F");
        Check(d, ids, """{"not":{"field":"tenant","op":"isNull"}}""", "A", "B", "C", "E", "G", "H");
        Check(d, ids, """{"not":{"field":"tenant","op":"eq","value":"Acme"}}""", "B", "C", "E", "G", "H");
        Check(d, ids, """{"field":"tenant","op":"in","value":["Acme","Globex","missing"]}""", "A", "E");
    }

    /// <summary>A reference path joins Brand; a product without a brand never matches it.</summary>
    public static void Reference_path(Data d)
    {
        var (ids, lumina) = Seed(d);
        Check(d, ids, """{"field":"brand.name","op":"startsWith","value":"lu"}""", "A", "B", "G");
        Check(d, ids, """{"field":"brand.name","op":"ne","value":"Lumina"}""", "C", "D");
        Check(d, ids, "{\"field\":\"brand\",\"op\":\"eq\",\"value\":" + lumina.ToString(CultureInfo.InvariantCulture) + "}", "A", "B", "G");
        Check(d, ids, """{"field":"brand","op":"isNull"}""", "E", "F", "H");
        Check(d, ids, """{"all":[{"field":"brand.name","op":"eq","value":"Lumina"},{"field":"status","op":"ne","value":"Draft"}]}""", "B", "G");
    }

    /// <summary>No condition returns everything; a condition no row meets returns nothing, total 0.</summary>
    public static void No_restriction_and_nothing(Data d)
    {
        var (ids, _) = Seed(d);
        Check(d, ids, null, "A", "B", "C", "D", "E", "F", "G", "H");
        Check(d, ids, """{"field":"sku","op":"eq","value":"nope"}""");
    }

    public static void Soft_deleted_rows_stay_hidden(Data d)
    {
        var (ids, _) = Seed(d);
        using (var c = d.Open())
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = $"UPDATE \"{Product.Table}\" SET \"deleted_at\" = @d WHERE \"id\" = @id";
            foreach (var (name, value) in new (string, object)[]
                     { ("@d", d.Provider.Values.ToDb(Product.DeletedAt, new DateTime(2026, 10, 29, 10, 0, 0, DateTimeKind.Utc))!), ("@id", ids["B"]) })
            {
                var p = cmd.CreateParameter();
                p.ParameterName = name;
                p.Value = value;
                cmd.Parameters.Add(p);
            }
            Assert.Equal(1, cmd.ExecuteNonQuery());
        }
        ids.Remove("B");
        Check(d, ids, """{"field":"status","op":"ne","value":"Draft"}""", "C", "D", "E", "G", "H");
    }

    /// <summary>The user's view and filters narrow inside the row filter and cannot reach what it hides.</summary>
    public static void View_cannot_widen(Data d)
    {
        var (ids, _) = Seed(d);
        var filter = Filter("""{"field":"status","op":"ne","value":"Draft"}""");
        var request = new ListRequest
        {
            View = new CondCompare("status", CondOp.Eq, "Draft"), Filters = ["sku:eq:A"], AllowedFilters = ["sku", "status"],
        };
        var hidden = QueryResolver.NamedQuery(Model, AllProducts, request, d.Provider.Values, filter);
        Assert.True(hidden.IsValid, string.Join("; ", hidden.Errors));
        var r = Execute(d, hidden.Query!);
        Assert.Empty(r.Rows);
        Assert.Equal(0, r.Total);

        var any = QueryResolver.NamedQuery(Model, AllProducts,
            new ListRequest { View = new CondAny([new CondCompare("status", CondOp.Eq, "Draft"), new CondCompare("sku", CondOp.Eq, "B")]) },
            d.Provider.Values, filter);
        var visible = Execute(d, any.Query!);
        Assert.Equal(["B"], Skus(visible, d));
    }

    public static void Invalid_filter_fails(Data d)
    {
        Seed(d);
        var e = Assert.Throws<ExtensionFailedException>(() => Filter("""{"field":"status","op":"gt","value":"Draft"}"""));
        Assert.Equal(Contract, e.Contract);
        Assert.Throws<ExtensionFailedException>(() => Filter("""{"field":"nope","op":"eq","value":"x"}"""));
    }
}
