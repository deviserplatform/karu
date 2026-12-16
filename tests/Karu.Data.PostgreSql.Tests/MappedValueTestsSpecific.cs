using System.Data.Common;
using Karu.Data.Dialect;
using Karu.Data.PostgreSql;
using Karu.Metamodel;
using static Karu.Data.PostgreSql.Tests.TestSupport;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>Values and error mapping for mapped storage on PostgreSQL (add-storage-mapping design D8, D17).</summary>
public class MappedValueTestsSpecific
{
    private static readonly PostgreSqlValueConverter Conv = new();

    private static FieldDef Mapped(string name, FieldType type, string column, string? physicalType = null, ReferenceTarget? target = null) =>
        new(name, type, column, new Label(name, name), physicalType: physicalType, mapped: true, target: target);

    [Fact]
    public void Narrow_integers_widen_on_read_without_a_server()
    {
        var id = FieldDef.ForMappedId("CategoryID", "smallint");
        var reference = Mapped("category", FieldType.Ref, "CategoryID", "smallint", new ReferenceTarget("Sales.Category", "Categories", "sales", "CategoryID", true));
        var count = Mapped("lines", FieldType.Int, "Lines", "smallint");
        foreach (var f in new[] { id, reference })
        {
            Assert.Equal(7L, Assert.IsType<long>(Conv.FromDb(f, (short)7)));
            Assert.Equal(7L, Assert.IsType<long>(Conv.FromDb(f, 7)));
            Assert.Equal(7L, Assert.IsType<long>(Conv.FromDb(f, 7L)));
        }
        Assert.Equal(7, Assert.IsType<int>(Conv.FromDb(count, (short)7)));
        Assert.Equal(7, Assert.IsType<int>(Conv.FromDb(count, 7)));
        Assert.Equal(7, Assert.IsType<int>(Conv.FromDb(count, 7L)));
    }

    [Fact]
    public void A_32_bit_int_field_out_of_range_is_refused()
    {
        var f = Mapped("lines", FieldType.Int, "Lines", "integer");
        Assert.Equal(int.MaxValue, Conv.ToDb(f, (long)int.MaxValue));
        Assert.Throws<ValueConversionException>(() => Conv.ToDb(f, int.MaxValue + 1L));
        Assert.Throws<ValueConversionException>(() => Conv.ToDb(f, int.MinValue - 1L));
    }

    [Fact]
    public void Timestamp_physical_type_binds_unspecified_utc_wall_time_and_reads_utc()
    {
        var plain = Mapped("shipDate", FieldType.DateTime, "ShipDate");
        var stamp = Mapped("shipDate", FieldType.DateTime, "ShipDate", "timestamp");
        var local = new DateTimeOffset(2026, 5, 6, 8, 30, 0, TimeSpan.FromHours(2));

        var bound = Assert.IsType<DateTime>(Conv.ToDb(stamp, local));
        Assert.Equal(DateTimeKind.Unspecified, bound.Kind);
        Assert.Equal(new DateTime(2026, 5, 6, 6, 30, 0), bound);
        Assert.IsType<DateTimeOffset>(Conv.ToDb(plain, local));

        var read = Assert.IsType<DateTime>(Conv.FromDb(stamp, new DateTime(2026, 5, 6, 6, 30, 0, DateTimeKind.Unspecified)));
        Assert.Equal(DateTimeKind.Utc, read.Kind);
        Assert.Equal(new DateTime(2026, 5, 6, 6, 30, 0, DateTimeKind.Utc), read);
        // Without the declared type an unspecified value stays unexpected.
        Assert.Throws<ValueConversionException>(() => Conv.FromDb(plain, new DateTime(2026, 5, 6, 6, 30, 0, DateTimeKind.Unspecified)));
    }

    [Fact]
    public void Soft_delete_values_follow_the_strategy()
    {
        var now = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var stamp = MappedWriteGoldenSqlTests.MappedWriteEntity("T", new SoftDeleteDef(SoftDeleteKind.Timestamp, "C", "timestamp"));
        var tz = MappedWriteGoldenSqlTests.MappedWriteEntity("T", new SoftDeleteDef(SoftDeleteKind.Timestamp, "C"));
        var flag = MappedWriteGoldenSqlTests.MappedWriteEntity("T", new SoftDeleteDef(SoftDeleteKind.Flag, "F"));
        var none = MappedWriteGoldenSqlTests.MappedWriteEntity("T", SoftDeleteDef.None);
        var wall = Assert.IsType<DateTime>(Conv.ToSoftDeleteDb(stamp, now));
        Assert.Equal(DateTimeKind.Unspecified, wall.Kind);
        Assert.Equal(now.Ticks, wall.Ticks);
        Assert.Equal(new DateTimeOffset(now), Assert.IsType<DateTimeOffset>(Conv.ToSoftDeleteDb(tz, now)));
        Assert.Equal(true, Conv.ToSoftDeleteDb(flag, now));
        Assert.Throws<InvalidOperationException>(() => Conv.ToSoftDeleteDb(none, now));
    }

    private static DbCommand Cmd(DbConnection c, CompiledSql sql) => QueryAndWriteTests.Command(c, sql);

    [PostgresFact]
    public void Short_int_and_long_ids_references_and_ints_are_read_from_a_server()
    {
        using var schema = new PgSchema();
        using var c = schema.Open();
        Exec(c, $"CREATE TABLE \"{schema.Name}\".\"Cats\" (\"CatID\" smallint PRIMARY KEY, \"Parent\" smallint, \"Lines\" smallint, \"Qty\" integer, \"Big\" bigint)");
        Exec(c, $"INSERT INTO \"{schema.Name}\".\"Cats\" VALUES (3, 2, 4, 5, 6)");
        using var cmd = c.CreateCommand();
        cmd.CommandText = $"SELECT \"CatID\", \"Parent\", \"Lines\", \"Qty\", \"Big\" FROM \"{schema.Name}\".\"Cats\"";
        using var r = cmd.ExecuteReader();
        Assert.True(r.Read());
        Assert.IsType<short>(r.GetValue(0));
        var id = FieldDef.ForMappedId("CatID", "smallint");
        var parent = Mapped("parent", FieldType.Ref, "Parent", "smallint", new ReferenceTarget("Sales.Cat", "Cats", schema.Name, "CatID", true));
        Assert.Equal(3L, Conv.FromDb(id, r.GetValue(0)));
        Assert.Equal(2L, Conv.FromDb(parent, r.GetValue(1)));
        Assert.Equal(4, Conv.FromDb(Mapped("lines", FieldType.Int, "Lines", "smallint"), r.GetValue(2)));
        Assert.Equal(5, Conv.FromDb(Mapped("qty", FieldType.Int, "Qty", "integer"), r.GetValue(3)));
        Assert.Equal(6L, Conv.FromDb(Mapped("big", FieldType.Ref, "Big", target: new ReferenceTarget("Sales.Cat", "Cats", schema.Name, "CatID", true)), r.GetValue(4)));
    }

    [PostgresFact]
    public void Timestamp_without_time_zone_round_trips_utc_whatever_the_session_time_zone()
    {
        using var schema = new PgSchema();
        using var c = schema.Open();
        Exec(c, "SET TIME ZONE 'Asia/Tokyo'");
        Exec(c, $"CREATE TABLE \"{schema.Name}\".\"Stamps\" (\"StampID\" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, \"At\" timestamp)");
        var entity = EntityOf(schema.Name, "Stamps", SoftDeleteDef.None);
        var at = Mapped("at", FieldType.DateTime, "At", "timestamp");
        var utc = new DateTime(2026, 5, 6, 6, 30, 15, 250, DateTimeKind.Utc);
        var insert = new PostgreSqlWriteBuilder().Insert(EntityOfWith(entity, at), new Dictionary<string, object?> { ["at"] = Conv.ToDb(at, utc) });
        using (var cmd = Cmd(c, insert)) Assert.Equal(1L, Convert.ToInt64(cmd.ExecuteScalar()));

        Assert.Equal("2026-05-06 06:30:15.25", Scalar(c, $"SELECT \"At\"::text FROM \"{schema.Name}\".\"Stamps\""));
        var back = Conv.FromDb(at, Scalar(c, $"SELECT \"At\" FROM \"{schema.Name}\".\"Stamps\""));
        Assert.Equal(utc, back);
        Assert.Equal(DateTimeKind.Utc, ((DateTime)back!).Kind);
    }

    [PostgresFact]
    public void Writes_run_against_a_mapped_table_with_identity_sequence_flag_and_timestamp_columns()
    {
        using var schema = new PgSchema();
        using var c = schema.Open();
        var s = schema.Name;
        Exec(c, $"CREATE SEQUENCE \"{s}\".\"things_seq\" START 100");
        Exec(c, $"CREATE TABLE \"{s}\".\"Things\" (\"ThingID\" bigint PRIMARY KEY, \"CompanyName\" text, \"OrderDate\" timestamp, \"IsDeleted\" boolean)");
        Exec(c, $"CREATE TABLE \"{s}\".\"Orders\" (\"ThingID\" bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, \"CompanyName\" text, \"OrderDate\" timestamp, \"CancelledAt\" timestamp)");
        var writes = new PostgreSqlWriteBuilder();

        var flag = MappedWriteGoldenSqlTests.MappedWriteEntity("Things", new SoftDeleteDef(SoftDeleteKind.Flag, "IsDeleted"),
            KeyGeneration.Sequence, schema: s, sequence: $"\"{s}\".things_seq");
        using (var cmd = Cmd(c, writes.Insert(flag, new Dictionary<string, object?> { ["companyName"] = "a", ["orderDate"] = null })))
            Assert.Equal(100L, Convert.ToInt64(cmd.ExecuteScalar()));
        long Run(CompiledSql sql) { using var cmd = Cmd(c, sql); return cmd.ExecuteNonQuery(); }
        var rename = new Dictionary<string, object?> { ["companyName"] = "b" };

        Assert.Equal(1, Run(writes.Update(flag, 100, rename)));
        Assert.Equal(1, Run(writes.SoftDelete(flag, 100, Conv.ToSoftDeleteDb(flag, DateTime.UtcNow))));
        Assert.Equal(true, Scalar(c, $"SELECT \"IsDeleted\" FROM \"{s}\".\"Things\" WHERE \"ThingID\" = 100"));
        Assert.Equal(0, Run(writes.Update(flag, 100, rename)));
        Assert.Equal(0, Run(writes.SoftDelete(flag, 100, Conv.ToSoftDeleteDb(flag, DateTime.UtcNow))));
        // A null flag is live (design D1 item 1).
        Exec(c, $"INSERT INTO \"{s}\".\"Things\" (\"ThingID\", \"CompanyName\") VALUES (7, 'n')");
        Assert.Equal(1, Run(writes.Update(flag, 7, rename)));

        var order = MappedWriteGoldenSqlTests.MappedWriteEntity("Orders", new SoftDeleteDef(SoftDeleteKind.Timestamp, "CancelledAt", "timestamp"), schema: s);
        long orderId;
        using (var cmd = Cmd(c, writes.Insert(order, new Dictionary<string, object?> { ["companyName"] = "a", ["orderDate"] = null })))
            orderId = Convert.ToInt64(cmd.ExecuteScalar());
        var when = new DateTime(2026, 5, 6, 6, 30, 0, DateTimeKind.Utc);
        Assert.Equal(1, Run(writes.Update(order, orderId, rename)));
        Assert.Equal(1, Run(writes.SoftDelete(order, orderId, Conv.ToSoftDeleteDb(order, when))));
        Assert.Equal("2026-05-06 06:30:00", Scalar(c, $"SELECT \"CancelledAt\"::text FROM \"{s}\".\"Orders\""));
        Assert.Equal(0, Run(writes.Update(order, orderId, rename)));

        Assert.Equal(1, Run(writes.HardDelete(order, orderId)));
        Assert.Equal(0L, Scalar(c, $"SELECT COUNT(*) FROM \"{s}\".\"Orders\""));
    }

    private static EntityDef EntityOf(string schema, string table, SoftDeleteDef soft) =>
        MappedWriteGoldenSqlTests.MappedWriteEntity(table, soft, schema: schema);

    private static EntityDef EntityOfWith(EntityDef like, FieldDef field) =>
        new("sales", "Stamp", [field],
            storage: like.Storage, table: like.Table, id: FieldDef.ForMappedId("StampID"));

    [PostgresFact]
    public void Foreign_key_violation_is_mapped_and_a_unique_violation_is_not()
    {
        using var schema = new PgSchema();
        using var c = schema.Open();
        var s = schema.Name;
        Exec(c, $"CREATE TABLE \"{s}\".\"Parents\" (\"ThingID\" bigint PRIMARY KEY, \"Name\" text UNIQUE)");
        Exec(c, $"CREATE TABLE \"{s}\".\"Kids\" (\"KidID\" bigint PRIMARY KEY, \"Parent\" bigint NOT NULL REFERENCES \"{s}\".\"Parents\"(\"ThingID\"))");
        Exec(c, $"INSERT INTO \"{s}\".\"Parents\" VALUES (1, 'a')");
        Exec(c, $"INSERT INTO \"{s}\".\"Kids\" VALUES (1, 1)");
        var parent = MappedWriteGoldenSqlTests.MappedWriteEntity("Parents", SoftDeleteDef.None, deleteMode: DeleteMode.Hard, schema: s);

        using var cmd = Cmd(c, schema.Provider.Writes.HardDelete(parent, 1));
        var ex = Assert.ThrowsAny<DbException>(() => cmd.ExecuteNonQuery());
        Assert.True(schema.Provider.Errors.TryMapForeignKey(ex));
        Assert.Null(schema.Provider.Errors.TryMapUnique(ex, parent));

        var unique = Assert.ThrowsAny<DbException>(() => Exec(c, $"INSERT INTO \"{s}\".\"Parents\" VALUES (2, 'a')"));
        Assert.False(schema.Provider.Errors.TryMapForeignKey(unique));
    }

    [PostgresFact]
    public void Pilot_ux_index_is_still_mapped_to_its_field()
    {
        using var schema = new PgSchema();
        using var c = schema.Open();
        Exec(c, "CREATE TABLE catalogue_product (id bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY, sku text, deleted_at timestamptz)");
        Exec(c, "CREATE UNIQUE INDEX ux_catalogue_product_sku ON catalogue_product (sku) WHERE deleted_at IS NULL");
        Exec(c, "INSERT INTO catalogue_product (sku) VALUES ('a')");
        var ex = Assert.ThrowsAny<DbException>(() => Exec(c, "INSERT INTO catalogue_product (sku) VALUES ('a')"));
        Assert.Equal("sku", schema.Provider.Errors.TryMapUnique(ex, Product()));
        Assert.False(schema.Provider.Errors.TryMapForeignKey(ex));
    }
}
