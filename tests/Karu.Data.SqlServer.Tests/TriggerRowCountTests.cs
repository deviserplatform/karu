using System.Data.Common;
using System.Text.Json;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Records;
using Karu.Metamodel;
using static Karu.Data.SqlServer.Tests.TestSupport;

namespace Karu.Data.SqlServer.Tests;

/// <summary>Code-built mapped entities over the extras fixture's tables (<c>stock</c>, <c>seq_items</c>, <c>cities</c>) for the
/// existing-database write tests of add-sqlserver-existing-databases group 5.</summary>
internal static class ExistingDbModels
{
    public static EntityStorage Storage(SoftDeleteDef soft, DeleteMode? delete = null, KeyGeneration key = KeyGeneration.Identity,
        string? sequence = null, string? schema = null) =>
        new(StorageMode.Mapped, schema, key, sequence, soft, delete ?? (soft.IsSoft ? DeleteMode.Soft : DeleteMode.Hard), false, [], null);

    public static FieldDef F(string entity, string name, FieldType type, string column, bool required = false, bool unique = false,
        string? physical = null, decimal? max = null, int precision = 12, int scale = 2, bool readOnly = false) =>
        new(name, type, column, Label.ForField("legacy", entity, name), required: required, unique: unique, max: max,
            precision: precision, scale: scale, readOnly: readOnly, physicalType: physical, mapped: true);

    private static FieldDef[] StockFields(string entity) =>
    [
        F(entity, "code", FieldType.String, "code", physical: "nchar(4)", max: 4),
        F(entity, "qty", FieldType.Int, "qty", required: true, physical: "tinyint"),
        F(entity, "price", FieldType.Decimal, "price", physical: "money", precision: 19, scale: 4),
        F(entity, "smallPrice", FieldType.Decimal, "small_price", physical: "smallmoney", precision: 10, scale: 4),
        F(entity, "note", FieldType.String, "note", physical: "nvarchar(max)"),
        F(entity, "at", FieldType.DateTime, "at", physical: "datetimeoffset(3)"),
        F(entity, "stamp", FieldType.DateTime, "stamp", physical: "datetime"),
        F(entity, "minute", FieldType.DateTime, "minute", physical: "smalldatetime"),
    ];

    /// <summary><c>stock</c> with hard deletes; <c>Version</c> (rowversion) and <c>Total</c> (computed) are not mapped.</summary>
    public static readonly EntityDef StockHard = new("legacy", "StockHard", StockFields("StockHard"),
        storage: Storage(SoftDeleteDef.None), table: "stock", id: FieldDef.ForMappedId("stock_id", "int"));

    /// <summary><c>stock</c> with a flag soft delete on <c>is_gone</c> (the test adds the column).</summary>
    public static readonly EntityDef StockSoft = new("legacy", "StockSoft", StockFields("StockSoft"),
        storage: Storage(new SoftDeleteDef(SoftDeleteKind.Flag, "is_gone")), table: "stock", id: FieldDef.ForMappedId("stock_id", "int"));

    /// <summary><c>stock</c> read-only, mapping the computed column <c>Total</c>.</summary>
    public static readonly EntityDef StockView = new("legacy", "StockView",
        [
            F("StockView", "qty", FieldType.Int, "qty", required: true, physical: "tinyint", readOnly: true),
            F("StockView", "price", FieldType.Decimal, "price", physical: "money", precision: 19, scale: 4, readOnly: true),
            F("StockView", "total", FieldType.Decimal, "Total", physical: "money", precision: 19, scale: 4, readOnly: true),
        ],
        storage: Storage(SoftDeleteDef.None, DeleteMode.Disabled), table: "stock", id: FieldDef.ForMappedId("stock_id", "int"));

    public static AppModel Model(params EntityDef[] entities) => G5Models.Model(entities);

    public static JsonElement Body(object value) => JsonSerializer.SerializeToElement(value);

    /// <summary>A <see cref="TestDb"/> with the extras fixture loaded; the caller disposes it.</summary>
    public static TestDb ExtrasDb()
    {
        var db = new TestDb();
        try
        {
            using var c = db.Open();
            SqlServerLegacyFixtures.LoadExtras(c);
            return db;
        }
        catch { db.Dispose(); throw; }
    }

    public static long Count(DbConnection c, string sql) => Convert.ToInt64(c.ExecuteScalar(sql), System.Globalization.CultureInfo.InvariantCulture);

    public static string Errors(IEnumerable<FieldError> errors) => string.Join("; ", errors.Select(e => $"{e.Field}:{e.Code}:{e.Message}"));
}

/// <summary>Task 5.2 (design D7): the statement's own row count on a table with a trigger that does not set NOCOUNT, through
/// <c>RecordService</c> and code-built mapped entities.</summary>
public class TriggerRowCountTests
{
    private static RecordService Service(TestDb db, params EntityDef[] entities) =>
        new(db.Provider, ExistingDbModels.Model(entities));

    private static long NewStock(RecordService service, EntityDef entity, object body)
    {
        var created = service.Create(entity, ExistingDbModels.Body(body));
        Assert.True(created.IsValid, ExistingDbModels.Errors(created.Errors));
        return Convert.ToInt64(created.Record!["id"], System.Globalization.CultureInfo.InvariantCulture);
    }

    [SqlServerFact]
    public void The_driver_counts_the_trigger_and_the_provider_counts_the_statement()
    {
        using var db = ExistingDbModels.ExtrasDb();
        using var c = db.Open();
        c.Execute("INSERT INTO stock (code, qty) VALUES (N'a', 1)");
        var writes = db.Provider.Writes;
        var update = writes.Update(ExistingDbModels.StockHard, 1, new Dictionary<string, object?> { ["qty"] = 2 });
        var missing = writes.Update(ExistingDbModels.StockHard, 999, new Dictionary<string, object?> { ["qty"] = 2 });

        // The premise: the trigger's three INSERTs are added to the count the driver reports, also for a missing row.
        Assert.Equal(3, c.Execute(missing.Sql, new DynamicParameters(missing.Parameters)));
        Assert.Equal(0, db.Provider.AffectedRows(c, missing, null));
        Assert.Equal(1, db.Provider.AffectedRows(c, update, null));

        var delete = writes.HardDelete(ExistingDbModels.StockHard, 999);
        Assert.Equal(0, db.Provider.AffectedRows(c, delete, null));
        Assert.Equal(1, db.Provider.AffectedRows(c, writes.HardDelete(ExistingDbModels.StockHard, 1), null));
        Assert.Equal(0, db.Provider.AffectedRows(c, writes.HardDelete(ExistingDbModels.StockHard, 1), null));
    }

    [SqlServerFact]
    public void An_update_of_an_existing_row_succeeds()
    {
        using var db = ExistingDbModels.ExtrasDb();
        var service = Service(db, ExistingDbModels.StockHard);
        var id = NewStock(service, ExistingDbModels.StockHard, new { code = "ab", qty = 5 });
        var updated = service.Update(ExistingDbModels.StockHard, id, ExistingDbModels.Body(new { qty = 9 }));
        Assert.True(updated.IsValid, ExistingDbModels.Errors(updated.Errors));
        Assert.False(updated.NotFound);
        Assert.Equal(9, service.Get(ExistingDbModels.StockHard, id)!["qty"]);
    }

    [SqlServerFact]
    public void An_update_of_a_missing_row_is_not_found_and_writes_no_stock_row()
    {
        using var db = ExistingDbModels.ExtrasDb();
        var service = Service(db, ExistingDbModels.StockHard);
        using var c = db.Open();
        var result = service.Update(ExistingDbModels.StockHard, 999, ExistingDbModels.Body(new { qty = 1 }));
        Assert.True(result.NotFound);
        Assert.Equal(0, ExistingDbModels.Count(c, "SELECT COUNT(*) FROM stock"));
    }

    [SqlServerFact]
    public void A_hard_delete_twice_is_deleted_then_not_found()
    {
        using var db = ExistingDbModels.ExtrasDb();
        var service = Service(db, ExistingDbModels.StockHard);
        var id = NewStock(service, ExistingDbModels.StockHard, new { code = "ab", qty = 5 });
        Assert.True(service.Delete(ExistingDbModels.StockHard, id).IsDeleted);
        Assert.Equal(DeleteStatus.Missing, service.Delete(ExistingDbModels.StockHard, id).Status);
        using var c = db.Open();
        Assert.Equal(0, ExistingDbModels.Count(c, "SELECT COUNT(*) FROM stock"));
    }

    [SqlServerFact]
    public void A_soft_delete_on_a_mapped_flag_is_deleted_then_not_found()
    {
        using var db = ExistingDbModels.ExtrasDb();
        using (var c = db.Open()) c.Execute("ALTER TABLE stock ADD is_gone bit NULL");
        var service = Service(db, ExistingDbModels.StockSoft);
        var id = NewStock(service, ExistingDbModels.StockSoft, new { code = "ab", qty = 5 });
        Assert.True(service.Delete(ExistingDbModels.StockSoft, id).IsDeleted);
        Assert.Equal(DeleteStatus.Missing, service.Delete(ExistingDbModels.StockSoft, id).Status);
        using var d = db.Open();
        Assert.Equal(1, ExistingDbModels.Count(d, $"SELECT COUNT(*) FROM stock WHERE stock_id = {id} AND is_gone = 1"));
    }

    [SqlServerFact]
    public void An_update_that_breaks_a_unique_index_is_unique_not_not_found()
    {
        using var db = ExistingDbModels.ExtrasDb();
        using (var c = db.Open()) c.Execute("CREATE UNIQUE INDEX ux_stock_code ON stock (code)");
        var service = Service(db, ExistingDbModels.StockHard);
        NewStock(service, ExistingDbModels.StockHard, new { code = "a", qty = 1 });
        var second = NewStock(service, ExistingDbModels.StockHard, new { code = "b", qty = 1 });

        var clash = service.Update(ExistingDbModels.StockHard, second, ExistingDbModels.Body(new { code = "a", qty = 1 }));
        Assert.False(clash.NotFound);
        Assert.False(clash.IsValid);
        var error = Assert.Single(clash.Errors);
        Assert.Equal(("code", "unique"), (error.Field, error.Code));
        Assert.Equal("b", service.Get(ExistingDbModels.StockHard, second)!["code"]);

        var duplicate = service.Create(ExistingDbModels.StockHard, ExistingDbModels.Body(new { code = "a", qty = 3 }));
        Assert.Equal(("code", "unique"), (duplicate.Errors.Single().Field, duplicate.Errors.Single().Code));
    }

    [SqlServerFact]
    public void A_create_succeeds_although_the_rowversion_and_the_computed_column_are_unmapped_and_a_view_reads_the_computed_value()
    {
        using var db = ExistingDbModels.ExtrasDb();
        var service = Service(db, ExistingDbModels.StockHard, ExistingDbModels.StockView);
        var id = NewStock(service, ExistingDbModels.StockHard, new { code = "ab", qty = 5, price = "12.3456" });
        using var c = db.Open();
        Assert.Equal(1, ExistingDbModels.Count(c, "SELECT COUNT(*) FROM stock"));
        Assert.Equal(3, ExistingDbModels.Count(c, "SELECT COUNT(*) FROM stock_audit")); // the trigger ran
        Assert.Equal(8, ExistingDbModels.Count(c, "SELECT DATALENGTH(Version) FROM stock"));

        var view = service.Get(ExistingDbModels.StockView, id)!;
        Assert.Equal(61.728m, view["total"]);
        Assert.Equal(12.3456m, view["price"]);
        Assert.Equal(5, view["qty"]);
    }
}
