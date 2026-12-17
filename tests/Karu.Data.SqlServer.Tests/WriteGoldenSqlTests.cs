using System.Globalization;
using Karu.Data.Dialect;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using static Karu.Data.SqlServer.Tests.TestSupport;

namespace Karu.Data.SqlServer.Tests;

/// <summary>Golden SQL of <see cref="SqlServerWriteBuilder"/> (design D8) without a server: insert (identity, uuid generated, string
/// assigned, composite, no columns), update (also guarded), soft delete, hard delete and the key check. Goldens are
/// <c>sqlserver_write_*.sqlserver.sql</c>.</summary>
public class WriteGoldenSqlTests
{
    private static readonly SqlServerWriteBuilder Builder = new();
    private static readonly Guid Shipper = Guid.Parse("0b7e5c2a-1d3f-4a6b-8c9d-0e1f2a3b4c5d");

    private static void Golden(string name, CompiledSql sql)
    {
        var actual = $"-- {name}\n{sql.Sql}\n\n-- parameters\n" +
            string.Concat(sql.Parameters.Select(p => $"@{p.Key} = {Render(p.Value)}\n"));
        AssertGolden($"sqlserver_write_{name}.sqlserver.sql", actual);
    }

    private static string Render(object? value) => value switch
    {
        null => "NULL",
        DateTimeOffset d => $"{d.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)} ({nameof(DateTimeOffset)})",
        _ => $"{Convert.ToString(value, CultureInfo.InvariantCulture)} ({value.GetType().Name})",
    };

    private static Dictionary<string, object?> Values(params (string, object?)[] values) => values.ToDictionary(v => v.Item1, v => v.Item2);

    [Fact]
    public void Insert_identity_key() => Golden("insert_identity", Builder.Insert(G5Models.Product(),
        Values(("sku", "TV-55-OLED"), ("name", "OLED TV"), ("brand", 7L), ("price", 1499.90m))));

    [Fact]
    public void Insert_uuid_key_generated_by_the_database() => Golden("insert_uuid_generated", Builder.Insert(G5Models.Shipper(), Values(("name", "Speedy"))));

    [Fact]
    public void Insert_uuid_key_assigned() => Golden("insert_uuid_assigned", Builder.Insert(G5Models.Carrier(), Values(("id", Shipper), ("name", "Speedy"))));

    [Fact]
    public void Insert_string_key_assigned() => Golden("insert_string_assigned", Builder.Insert(G5Models.Territory(), Values(("id", "EU/WEST,2"), ("name", "West"))));

    [Fact]
    public void Insert_composite_key() => Golden("insert_composite", Builder.Insert(G5Models.OrderLine(), Values(("order", 10248L), ("product", 11), ("quantity", 5))));

    [Fact]
    public void Insert_without_columns_uses_default_values()
    {
        var entity = new EntityDef("catalogue", "Marker", []);
        Golden("insert_default_values", Builder.Insert(entity, Values()));
    }

    [Fact]
    public void Update_by_key() => Golden("update", Builder.Update(G5Models.Product(), RecordKey.Of(7L), Values(("name", "New name"), ("price", 10.00m))));

    [Fact]
    public void Update_with_a_guard() => Golden("update_guarded", Builder.Update(G5Models.Product(), RecordKey.Of(7L), Values(("name", "New name")),
        new UpdateGuard("name", ["Old", "Older"])));

    [Fact]
    public void Update_uuid_key_binds_a_guid() => Golden("update_uuid", Builder.Update(G5Models.Shipper(), RecordKey.Of(Shipper), Values(("name", "Speedy 2"))));

    [Fact]
    public void Update_composite_key() => Golden("update_composite", Builder.Update(G5Models.OrderLine(), RecordKey.Of(10248L, 11L), Values(("quantity", 6))));

    [Fact]
    public void Soft_delete() => Golden("soft_delete", Builder.SoftDelete(G5Models.Product(), RecordKey.Of(7L),
        new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero)));

    [Fact]
    public void Hard_delete_string_key() => Golden("hard_delete_string", Builder.HardDelete(G5Models.Territory(), RecordKey.Of("EU/WEST,2")));

    [Fact]
    public void Hard_delete_composite_key() => Golden("hard_delete_composite", Builder.HardDelete(G5Models.OrderLine(), RecordKey.Of(10248L, 11L)));

    [Fact]
    public void Key_exists_counts_soft_deleted_rows() => Golden("key_exists", Builder.KeyExists(G5Models.Territory(), RecordKey.Of("EU/WEST,2")));

    [Fact]
    public void Insert_refuses_a_generated_key_and_a_missing_assigned_key()
    {
        Assert.Throws<ArgumentException>(() => Builder.Insert(G5Models.Product(), Values(("id", 5L), ("sku", "x"))));
        Assert.Throws<NotSupportedException>(() => Builder.Insert(G5Models.Territory(), Values(("name", "West"))));
        Assert.Throws<ArgumentException>(() => Builder.Insert(G5Models.Product(), Values(("nope", 1))));
    }

    [Fact]
    public void Update_refuses_the_key_deletedAt_and_an_empty_update()
    {
        var product = G5Models.Product();
        Assert.Throws<ArgumentException>(() => Builder.Update(product, RecordKey.Of(1L), Values(("id", 5L))));
        Assert.Throws<ArgumentException>(() => Builder.Update(product, RecordKey.Of(1L), Values(("deletedAt", DateTimeOffset.UtcNow))));
        Assert.Throws<ArgumentException>(() => Builder.Update(product, RecordKey.Of(1L), Values()));
    }

    [Fact]
    public void Values_are_parameters_and_identifiers_are_quoted()
    {
        const string hostile = "x'); DROP TABLE catalogue_product; --";
        var sql = Builder.Insert(G5Models.Product(), Values(("sku", "a"), ("name", hostile), ("brand", 1L), ("price", 1m)));
        Assert.DoesNotContain("DROP", sql.Sql);
        Assert.Equal(hostile, sql.Parameters["p1"]);
        Assert.Contains("INTO \"catalogue_product\" (\"sku\", \"name\", \"brand_id\", \"price\")", sql.Sql);
    }
}
