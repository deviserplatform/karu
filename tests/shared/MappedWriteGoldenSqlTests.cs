using System.Globalization;
using Karu.Data.Dialect;
using Karu.Metamodel;

namespace Karu.Tests;

/// <summary>Golden SQL of the write builder for mapped entities (add-storage-mapping design D8): quoted mixed-case names,
/// the live condition of each soft-delete strategy, hard delete.</summary>
public class MappedWriteGoldenSqlTests
{
    private static readonly IDialectProvider Provider = Dialect.OfflineProvider();
    private static readonly IWriteBuilder Builder = Provider.Writes;
    private static readonly IValueConverter Values = Provider.Values;

    internal static EntityDef MappedWriteEntity(string table, SoftDeleteDef softDelete, KeyGeneration key = KeyGeneration.Identity,
        DeleteMode deleteMode = DeleteMode.Soft, string? schema = Dialect.MappedWriteSchema, string? sequence = null)
    {
        var storage = new EntityStorage(StorageMode.Mapped, schema, key, sequence, softDelete, deleteMode, false, [], null);
        FieldDef F(string name, FieldType type, string column) => new(name, type, column, new Label(name, name), mapped: true);
        return new EntityDef("sales", "Thing",
            [F("companyName", FieldType.String, "CompanyName"), F("orderDate", FieldType.DateTime, "OrderDate")],
            storage: storage, table: table, id: FieldDef.ForMappedId("ThingID"));
    }

    internal static void Golden(string name, CompiledSql sql)
    {
        var actual = $"-- {name}\n{sql.Sql}\n\n-- parameters\n" +
            string.Concat(sql.Parameters.Select(p => $"@{p.Key} = {Render(p.Value)}\n"));
        TestSupport.AssertGolden(Dialect.GoldenFile($"mapped_write_{name}"), actual);
    }

    private static string Render(object? value) => value switch
    {
        null => "NULL",
        _ when Dialect.MappedParameterText(value) is { } text => text,
        DateTime d => $"{d:yyyy-MM-dd HH:mm:ss} ({d.Kind})",
        _ => $"{Convert.ToString(value, CultureInfo.InvariantCulture)} ({value.GetType().Name})",
    };

    internal static readonly SoftDeleteDef Flag = new(SoftDeleteKind.Flag, "IsDeleted");

    private static IReadOnlyDictionary<string, object?> Row() => Dialect.MappedWriteRow();

    [Fact] public void Insert_identity() => Golden("insert_identity", Builder.Insert(MappedWriteEntity("Things", Flag), Row()));
    [Fact] public void Insert_default() => Golden("insert_default", Builder.Insert(MappedWriteEntity("Things", Flag, KeyGeneration.Default), Row()));
    [Fact] public void Update_flag_live() => Golden("update_flag", Builder.Update(MappedWriteEntity("Things", Flag), 7, Row()));
    [Fact] public void Update_timestamp_live() => Golden("update_timestamp", Builder.Update(MappedWriteEntity("Things", Dialect.MappedStampDelete), 7, Row()));
    [Fact] public void Update_no_soft_delete() => Golden("update_none", Builder.Update(MappedWriteEntity("Things", SoftDeleteDef.None, deleteMode: DeleteMode.Hard), 7, Row()));

    [Fact]
    public void Update_guarded_flag() => Golden("update_flag_guarded",
        Builder.Update(MappedWriteEntity("Things", Flag), 7, Row(), new UpdateGuard("companyName", ["Acme", "Beta"])));

    [Fact]
    public void Soft_delete_timestamp()
    {
        var entity = MappedWriteEntity("Things", Dialect.MappedStampDelete);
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
    public void Mapped_update_rejects_the_id_and_unknown_fields()
    {
        var entity = MappedWriteEntity("Things", Flag);
        Assert.Throws<ArgumentException>(() => Builder.Update(entity, 7, new Dictionary<string, object?> { ["id"] = 8L }));
        Assert.Throws<ArgumentException>(() => Builder.Update(entity, 7, new Dictionary<string, object?> { ["deletedAt"] = null }));
    }
}
