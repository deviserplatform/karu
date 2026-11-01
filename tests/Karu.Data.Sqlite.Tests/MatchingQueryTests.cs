using System.Data.Common;
using System.Globalization;
using System.Text.Json;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Data.Records;
using Karu.Data.Schema;
using Karu.Metamodel;

namespace Karu.Data.Sqlite.Tests;

/// <summary>
/// QueryResolver.Matching, ReferencedBy, the guarded update and the soft delete on SQLite (design D9 and the parity
/// hazards). The PostgreSQL project's MatchingQueryTests runs the same code-built model, data and expectations.
/// </summary>
public class MatchingQueryTests : IDisposable
{
    private readonly TestSupport.TempDb _db = new();
    private readonly RecordService _service;

    public MatchingQueryTests()
    {
        using (var c = _db.Open())
            foreach (var e in MatchShop.Entities)
                TestSupport.Exec(c, string.Join("\n", SchemaOperation.ForNewEntity(e).Select(_db.Provider.Ddl.Render)));
        _service = new RecordService(_db.Provider, MatchShop.Model);
    }

    public void Dispose() => _db.Dispose();

    private MatchShop.Data D => new(_service, _db.Provider, _db.Open);

    [Fact] public void StartsWith_ok_matches_OK_1_but_not_a_non_ascii_letter_or_null() => MatchShop.StartsWith_folds_ascii_only_and_skips_null(D);
    [Fact] public void Not_in_on_a_null_status_matches_nothing() => MatchShop.Not_in_on_a_null_status_matches_nothing(D);
    [Fact] public void Reference_path_condition() => MatchShop.Reference_path_condition_with_live_first(D);
    [Fact] public void ReferencedBy_counts_live_rows_only() => MatchShop.Referenced_by_counts_live_rows_only(D);
    [Fact] public void Guarded_update_whose_guard_misses_affects_no_row() => MatchShop.Guarded_update_whose_guard_misses_affects_no_row(D);
    [Fact] public void SoftDelete_stores_utc_that_reads_back_to_the_millisecond() => MatchShop.Soft_delete_stores_utc_to_the_millisecond(D);
}

/// <summary>The fixture model, data and expectations of the Matching parity tests (copied in the PostgreSQL project;
/// keep the two in step).</summary>
internal static class MatchShop
{
    internal sealed record Data(RecordService Service, IDialectProvider Provider, Func<DbConnection> Open);

    private static FieldDef F(string entity, string name, FieldType type, bool required = false, bool unique = false,
        IReadOnlyList<string>? values = null) =>
        new(name, type, Naming.Column(name), Label.ForField("shop", entity, name), required: required, unique: unique,
            enumValues: values);

    private static FieldDef Ref(string entity, string name, string target, bool required = false) =>
        new(name, FieldType.Ref, Naming.ReferenceColumn(name), Label.ForField("shop", entity, name), required: required,
            target: new ReferenceTarget("Shop." + target, Naming.Table("shop", target)));

    public static readonly EntityDef Brand = new("shop", "Brand", [F("Brand", "name", FieldType.String, required: true)]);
    public static readonly EntityDef Category = new("shop", "Category",
        [F("Category", "name", FieldType.String, required: true), Ref("Category", "parent", "Category")]);
    public static readonly EntityDef Product = new("shop", "Product",
    [
        F("Product", "sku", FieldType.String, required: true, unique: true),
        Ref("Product", "brand", "Brand", required: true),
        Ref("Product", "category", "Category"),
        F("Product", "status", FieldType.Enum, values: ["Draft", "Active", "Discontinued"]),
        F("Product", "note", FieldType.String),
    ]);

    public static readonly EntityDef[] Entities = [Brand, Category, Product];

    public static readonly AppModel Model = new("shop", "Shop",
        [new FeatureDef("shop", "Shop", [Brand, Category, Product], [])], new DataSourceDef("default", "sqlite", null));

    private static long Create(Data d, EntityDef entity, object body)
    {
        var r = d.Service.Create(entity, JsonSerializer.SerializeToElement(body));
        Assert.True(r.IsValid, string.Join("; ", r.Errors));
        return (long)r.Record!["id"]!;
    }

    private static long NewBrand(Data d, string name) => Create(d, Brand, new { name });
    private static long NewCategory(Data d, string name, long? parent = null) => Create(d, Category, new { name, parent });

    private static long NewProduct(Data d, string sku, long brand, string? status = "Active", string? note = null,
        long? category = null) =>
        Create(d, Product, new { sku, brand, category, status, note });

    private static List<long> Matching(Data d, EntityDef entity, IReadOnlyList<long> ids, ConditionDef? condition)
    {
        var compiled = d.Provider.QueryCompiler.Compile(QueryResolver.Matching(Model, entity, ids, condition, d.Provider.Values));
        using var c = d.Open();
        return c.Query(compiled.Data.Sql, new DynamicParameters(compiled.Data.Parameters))
            .Select(row => Convert.ToInt64(((IDictionary<string, object?>)row)[compiled.Select[0].OutputName], CultureInfo.InvariantCulture))
            .ToList();
    }

    private static long Count(Data d, ResolvedQuery query)
    {
        var count = d.Provider.QueryCompiler.Compile(query).Count;
        using var c = d.Open();
        return Convert.ToInt64(c.ExecuteScalar(count.Sql, new DynamicParameters(count.Parameters)), CultureInfo.InvariantCulture);
    }

    private static int Execute(Data d, CompiledSql sql)
    {
        using var c = d.Open();
        return c.Execute(sql.Sql, new DynamicParameters(sql.Parameters));
    }

    private static int SoftDelete(Data d, EntityDef entity, long id, DateTime at) =>
        Execute(d, d.Provider.Writes.SoftDelete(entity, id, d.Provider.Values.ToDb(entity.DeletedAt, at)!));

    private static object? Stored(Data d, EntityDef entity, string field, long id)
    {
        using var c = d.Open();
        var column = entity.Field(field)!.Column;
        return c.ExecuteScalar($"SELECT \"{column}\" FROM \"{entity.Table}\" WHERE \"id\" = @id", new { id });
    }

    public static void StartsWith_folds_ascii_only_and_skips_null(Data d)
    {
        var brand = NewBrand(d, "Lumina");
        var ok = NewProduct(d, "P1", brand, note: "OK-1");
        var nordic = NewProduct(d, "P2", brand, note: "Øk");
        var none = NewProduct(d, "P3", brand, note: null);
        Assert.Equal([ok], Matching(d, Product, [ok, nordic, none], new CondCompare("note", CondOp.StartsWith, "ok")));
    }

    public static void Not_in_on_a_null_status_matches_nothing(Data d)
    {
        var brand = NewBrand(d, "Lumina");
        var unset = NewProduct(d, "P1", brand, status: null);
        var draft = NewProduct(d, "P2", brand, status: "Draft");
        var notDiscontinued = new CondNot(new CondCompare("status", CondOp.In, new[] { "Discontinued" }));
        Assert.Empty(Matching(d, Product, [unset], notDiscontinued));
        Assert.Equal([draft], Matching(d, Product, [unset, draft], notDiscontinued));
    }

    public static void Reference_path_condition_with_live_first(Data d)
    {
        var lumina = NewBrand(d, "Lumina");
        var orbit = NewBrand(d, "Orbit");
        var top = NewCategory(d, "Screens");
        var tv = NewCategory(d, "TV", top);
        var a = NewProduct(d, "P1", lumina, category: tv);
        var b = NewProduct(d, "P2", orbit, category: tv);
        var c = NewProduct(d, "P3", lumina);
        var gone = NewProduct(d, "P4", lumina, category: tv);
        Assert.Equal(1, SoftDelete(d, Product, gone, new DateTime(2026, 10, 30, 8, 0, 0, DateTimeKind.Utc)));
        long[] all = [a, b, c, gone];

        Assert.Equal([a, c], Matching(d, Product, all, new CondCompare("brand.name", CondOp.StartsWith, "lum")));
        Assert.Equal([a, b], Matching(d, Product, all, new CondCompare("category.parent.name", CondOp.Eq, "Screens")));
        Assert.Equal([a], Matching(d, Product, all, new CondAll(
            [new CondCompare("brand.name", CondOp.Eq, "Lumina"), new CondCompare("category.parent.name", CondOp.Eq, "Screens")])));
        Assert.Equal([a, b, c], Matching(d, Product, all, null));
        Assert.Equal([c], Matching(d, Product, [c, 999_999], null));
        Assert.Empty(Matching(d, Product, [], null));
    }

    public static void Referenced_by_counts_live_rows_only(Data d)
    {
        var lumina = NewBrand(d, "Lumina");
        var orbit = NewBrand(d, "Orbit");
        NewProduct(d, "P1", lumina);
        NewProduct(d, "P2", lumina);
        var gone = NewProduct(d, "P3", lumina);
        NewProduct(d, "P4", orbit);
        Assert.Equal(1, SoftDelete(d, Product, gone, new DateTime(2026, 10, 30, 8, 0, 0, DateTimeKind.Utc)));
        var brandRef = Product.Field("brand")!;
        Assert.Equal(2, Count(d, QueryResolver.ReferencedBy(Product, brandRef, lumina)));
        Assert.Equal(1, Count(d, QueryResolver.ReferencedBy(Product, brandRef, orbit)));

        // A self reference: the root points at itself, which does not count; one live child does, a deleted one not.
        var root = NewCategory(d, "Root");
        using (var c = d.Open())
            Assert.Equal(1, c.Execute($"UPDATE \"{Category.Table}\" SET \"parent_id\" = \"id\" WHERE \"id\" = @id", new { id = root }));
        NewCategory(d, "Child", root);
        var deletedChild = NewCategory(d, "Old child", root);
        Assert.Equal(1, SoftDelete(d, Category, deletedChild, new DateTime(2026, 10, 30, 8, 0, 0, DateTimeKind.Utc)));
        var parentRef = Category.Field("parent")!;
        Assert.Equal(1, Count(d, QueryResolver.ReferencedBy(Category, parentRef, root)));
        var lone = NewCategory(d, "Lone");
        using (var c = d.Open())
            c.Execute($"UPDATE \"{Category.Table}\" SET \"parent_id\" = \"id\" WHERE \"id\" = @id", new { id = lone });
        Assert.Equal(0, Count(d, QueryResolver.ReferencedBy(Category, parentRef, lone)));
    }

    public static void Guarded_update_whose_guard_misses_affects_no_row(Data d)
    {
        var brand = NewBrand(d, "Lumina");
        var p = NewProduct(d, "P1", brand, status: "Active");
        var status = Product.Field("status")!;
        var values = d.Provider.Values;
        var set = new Dictionary<string, object?> { ["status"] = values.ToDb(status, "Discontinued") };

        Assert.Equal(0, Execute(d, d.Provider.Writes.Update(Product, p, set, new UpdateGuard("status", [values.ToDb(status, "Draft")]))));
        Assert.Equal("Active", Stored(d, Product, "status", p));

        var guard = new UpdateGuard("status", [values.ToDb(status, "Draft"), values.ToDb(status, "Active")]);
        Assert.Equal(1, Execute(d, d.Provider.Writes.Update(Product, p, set, guard)));
        Assert.Equal("Discontinued", Stored(d, Product, "status", p));
    }

    public static void Soft_delete_stores_utc_to_the_millisecond(Data d)
    {
        var brand = NewBrand(d, "Lumina");
        var p = NewProduct(d, "TV-55-OLED", brand);
        var now = DateTime.UtcNow;
        var at = new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);
        at = at.Millisecond == 0 ? at.AddMilliseconds(987) : at; // a non-zero millisecond part on every run

        Assert.Equal(1, SoftDelete(d, Product, p, at));
        var back = d.Provider.Values.FromDb(Product.DeletedAt, Stored(d, Product, "deletedAt", p));
        var read = Assert.IsType<DateTime>(back);
        Assert.Equal(DateTimeKind.Utc, read.Kind);
        Assert.Equal(at, read);
        Assert.Equal(at.Ticks, read.Ticks);

        // The row stays, with its other values, and is no longer live; a second delete affects nothing.
        Assert.Equal("TV-55-OLED", Stored(d, Product, "sku", p));
        Assert.Equal(0, Count(d, QueryResolver.Exists(Product, p)));
        Assert.Equal(0, SoftDelete(d, Product, p, at.AddSeconds(1)));
        Assert.Equal(at, d.Provider.Values.FromDb(Product.DeletedAt, Stored(d, Product, "deletedAt", p)));
    }
}
