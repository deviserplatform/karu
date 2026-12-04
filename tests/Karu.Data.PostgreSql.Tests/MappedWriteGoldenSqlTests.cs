using System.Globalization;
using System.Text;
using Karu.Data.Dialect;
using Karu.Metamodel;
using static Karu.Data.PostgreSql.Tests.TestSupport;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>Golden SQL of the write builder for mapped entities (add-storage-mapping design D8): quoted mixed-case names,
/// the live condition of each soft-delete strategy, hard delete.</summary>
public class MappedWriteGoldenSqlTests
{
    private static readonly PostgreSqlWriteBuilder Builder = new();
    private static readonly PostgreSqlValueConverter Values = new();

    internal static EntityDef MappedWriteEntity(string table, SoftDeleteDef softDelete, KeyGeneration key = KeyGeneration.Identity,
        DeleteMode deleteMode = DeleteMode.Soft, string? schema = "Sales", string? sequence = null)
    {
        var storage = new EntityStorage(StorageMode.Mapped, schema, key, sequence, softDelete, deleteMode, false, [], null);
        FieldDef F(string name, FieldType type, string column) => new(name, type, column, new Label(name, name), mapped: true);
        return new EntityDef("sales", "Thing",
            [F("companyName", FieldType.String, "CompanyName"), F("orderDate", FieldType.DateTime, "OrderDate")],
            storage: storage, table: table, id: FieldDef.ForMappedId("ThingID"));
    }

    private static void Golden(string name, CompiledSql sql)
    {
        var actual = $"-- {name}\n{sql.Sql}\n\n-- parameters\n" +
            string.Concat(sql.Parameters.Select(p => $"@{p.Key} = {Render(p.Value)}\n"));
        var path = Path.Combine(GoldenDir, $"mapped_write_{name}.postgresql.sql");
        if (Environment.GetEnvironmentVariable("KARU_UPDATE_GOLDEN") == "1") File.WriteAllText(path, actual, new UTF8Encoding(false));
        Assert.True(File.Exists(path), $"Missing golden file {path}; run with KARU_UPDATE_GOLDEN=1 to create it.");
        var expected = File.ReadAllText(path);
        Assert.True(expected == actual, $"Golden SQL differs.{Environment.NewLine}--- expected ({path}){Environment.NewLine}{expected}{Environment.NewLine}--- actual{Environment.NewLine}{actual}");
    }

    private static string Render(object? value) => value switch
    {
        null => "NULL",
        DateTime d => $"{d:yyyy-MM-dd HH:mm:ss} ({d.Kind})",
        _ => $"{Convert.ToString(value, CultureInfo.InvariantCulture)} ({value.GetType().Name})",
    };

    private static readonly SoftDeleteDef Flag = new(SoftDeleteKind.Flag, "IsDeleted");
    private static readonly SoftDeleteDef Stamp = new(SoftDeleteKind.Timestamp, "CancelledAt", "timestamp");

    private static IReadOnlyDictionary<string, object?> Row() =>
        new Dictionary<string, object?> { ["companyName"] = "Acme", ["orderDate"] = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Unspecified) };

    [Fact] public void Insert_identity() => Golden("insert_identity", Builder.Insert(MappedWriteEntity("Things", Flag), Row()));
    [Fact]
    public void Insert_sequence() => Golden("insert_sequence",
        Builder.Insert(MappedWriteEntity("Things", Flag, KeyGeneration.Sequence, sequence: "Sales.things_seq"), Row()));

    [Fact] public void Insert_default() => Golden("insert_default", Builder.Insert(MappedWriteEntity("Things", Flag, KeyGeneration.Default), Row()));
    [Fact] public void Update_flag_live() => Golden("update_flag", Builder.Update(MappedWriteEntity("Things", Flag), 7, Row()));
    [Fact] public void Update_timestamp_live() => Golden("update_timestamp", Builder.Update(MappedWriteEntity("Things", Stamp), 7, Row()));
    [Fact] public void Update_no_soft_delete() => Golden("update_none", Builder.Update(MappedWriteEntity("Things", SoftDeleteDef.None, deleteMode: DeleteMode.Hard), 7, Row()));

    [Fact]
    public void Update_guarded_flag() => Golden("update_flag_guarded",
        Builder.Update(MappedWriteEntity("Things", Flag), 7, Row(), new UpdateGuard("companyName", ["Acme", "Beta"])));

    [Fact]
    public void Soft_delete_timestamp()
    {
        var entity = MappedWriteEntity("Things", Stamp);
        Golden("soft_delete_timestamp", Builder.SoftDelete(entity, 7, Values.ToSoftDeleteDb(entity, new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc))));
    }

    [Fact]
    public void Soft_delete_flag()
    {
        var entity = MappedWriteEntity("Things", Flag);
        Golden("soft_delete_flag", Builder.SoftDelete(entity, 7, Values.ToSoftDeleteDb(entity, DateTime.UtcNow)));
    }

    [Fact] public void Hard_delete() => Golden("hard_delete", Builder.HardDelete(MappedWriteEntity("Things", SoftDeleteDef.None, deleteMode: DeleteMode.Hard), 7));

    [Fact]
    public void Soft_delete_of_an_entity_without_one_is_refused() =>
        Assert.Throws<InvalidOperationException>(() => Builder.SoftDelete(MappedWriteEntity("Things", SoftDeleteDef.None, deleteMode: DeleteMode.Hard), 7, 1L));

    [Fact]
    public void Key_none_is_refused_and_unqualified_names_stay_unqualified()
    {
        Assert.Throws<NotSupportedException>(() => Builder.Insert(MappedWriteEntity("Things", Flag, KeyGeneration.None), Row()));
        var plain = Builder.HardDelete(MappedWriteEntity("things", SoftDeleteDef.None, deleteMode: DeleteMode.Hard, schema: null), 7);
        Assert.Equal("DELETE FROM \"things\" WHERE \"ThingID\" = @id", plain.Sql);
    }

    [Fact]
    public void Mapped_update_rejects_the_id_and_unknown_fields()
    {
        var entity = MappedWriteEntity("Things", Flag);
        Assert.Throws<ArgumentException>(() => Builder.Update(entity, 7, new Dictionary<string, object?> { ["id"] = 8L }));
        Assert.Throws<ArgumentException>(() => Builder.Update(entity, 7, new Dictionary<string, object?> { ["deletedAt"] = null }));
    }
}
