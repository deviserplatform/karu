using System.Data.Common;
using Karu.Data.Schema;
using Karu.Metamodel;
using static Karu.Data.SqlServer.Tests.TestSupport;

namespace Karu.Data.SqlServer.Tests;

/// <summary>add-record-keys D5 on SQL Server (design D6): the DDL of each declared id form, as goldens without a server and
/// then run in a <see cref="TestDb"/>. The entities mirror those of the shared declared-id tests.</summary>
public class SqlServerDeclaredIdDdlTests
{
    private static KeyDef Key(KeyType type, bool assigned, int? max) => new([FieldDef.ForDeclaredId(type, assigned, max)], KeySource.Declared, type,
        assigned, assigned ? KeyGeneration.None : type == KeyType.Uuid ? KeyGeneration.Default : KeyGeneration.Identity, max);

    private static FieldDef Name() => new("name", FieldType.String, "name", Label.ForField("logistics", "Entity", "name"), required: true, max: 100);

    private static EntityDef IntAssigned() => new("logistics", "Code", [Name()], key: Key(KeyType.Int, true, null));
    private static EntityDef Shipper() => new("logistics", "Shipper", [Name()], key: Key(KeyType.Uuid, false, null));
    private static EntityDef UuidAssigned() => new("logistics", "Carrier", [Name()], key: Key(KeyType.Uuid, true, null));
    private static EntityDef Territory() => new("logistics", "Territory", [Name()], key: Key(KeyType.String, true, 20));

    private static EntityDef Parcel() => new("logistics", "Parcel",
    [
        Name(),
        new FieldDef("shipper", FieldType.Ref, Naming.ReferenceColumn("shipper"), Label.ForField("logistics", "Parcel", "shipper"), required: true,
            target: new ReferenceTarget("Logistics.Shipper", "logistics_shipper", KeyType: KeyType.Uuid)),
        new FieldDef("territory", FieldType.Ref, Naming.ReferenceColumn("territory"), Label.ForField("logistics", "Parcel", "territory"), required: false,
            target: new ReferenceTarget("Logistics.Territory", "logistics_territory", KeyType: KeyType.String, KeyMaxLength: 20)),
    ]);

    private static string Render(SqlServerProvider p, EntityDef entity) =>
        string.Join("\n\n", SchemaOperation.ForNewEntity(entity).Select(p.Ddl.Render)) + "\n";

    [Theory]
    [InlineData("int_assigned", "\"id\" bigint CONSTRAINT \"pk_logistics_code\" PRIMARY KEY CONSTRAINT \"ck_logistics_code_id\" CHECK (\"id\" > 0)")]
    [InlineData("uuid", "\"id\" uniqueidentifier CONSTRAINT \"pk_logistics_shipper\" PRIMARY KEY CONSTRAINT \"df_logistics_shipper_id\" DEFAULT NEWID()")]
    [InlineData("uuid_assigned", "\"id\" uniqueidentifier CONSTRAINT \"pk_logistics_carrier\" PRIMARY KEY,")]
    [InlineData("string", "\"id\" nvarchar(20) COLLATE Latin1_General_100_BIN2 CONSTRAINT \"pk_logistics_territory\" PRIMARY KEY CONSTRAINT \"ck_logistics_territory_id\" CHECK (DATALENGTH(\"id\") > 0)")]
    public void Each_form_matches_its_golden_without_a_server(string form, string fragment)
    {
        var entity = form switch
        {
            "int_assigned" => IntAssigned(), "uuid" => Shipper(), "uuid_assigned" => UuidAssigned(), _ => Territory(),
        };
        var actual = Render(new SqlServerProvider(null), entity);
        AssertGolden($"declared_id_{form}.sqlserver.sql", actual);
        Assert.Contains(fragment, actual);
    }

    [Fact]
    public void A_reference_to_a_uuid_or_string_key_has_the_target_type_without_a_server()
    {
        var actual = Render(new SqlServerProvider(null), Parcel());
        AssertGolden("declared_id_parcel.sqlserver.sql", actual);
        Assert.Contains("\"shipper_id\" uniqueidentifier NOT NULL CONSTRAINT \"fk_logistics_parcel_shipper_id\" REFERENCES \"logistics_shipper\" (\"id\")", actual);
        Assert.Contains("\"territory_id\" nvarchar(20) COLLATE Latin1_General_100_BIN2 CONSTRAINT \"fk_logistics_parcel_territory_id\" REFERENCES \"logistics_territory\" (\"id\")", actual);
    }

    [Fact]
    public void A_reference_to_a_string_key_of_unknown_length_is_the_longest_a_string_id_may_be()
    {
        var target = new ReferenceTarget("Logistics.Territory", "logistics_territory", KeyType: KeyType.String);
        var field = new FieldDef("territory", FieldType.Ref, "territory_id", new Label("t", "Territory"), target: target);
        Assert.Equal("nvarchar(450) COLLATE Latin1_General_100_BIN2 CONSTRAINT \"fk_t_territory_id\" REFERENCES \"logistics_territory\" (\"id\")",
            new SqlServerTypeMapper().ColumnDefinition(field, "t"));
    }

    [Fact]
    public void The_default_id_is_unchanged()
    {
        Assert.Equal("bigint IDENTITY(1,1) PRIMARY KEY", new SqlServerTypeMapper().ColumnType(FieldDef.PlatformId));
    }

    [DbFact]
    public void References_have_the_matching_column_type_and_work_on_a_real_database()
    {
        using var db = new TestDb();
        using var c = db.Open();
        foreach (var e in new[] { Shipper(), Territory(), Parcel() }) Exec(c, Render(db.Provider, e));
        Assert.Equal("uniqueidentifier", Scalar(c, "SELECT TYPE_NAME(user_type_id) FROM sys.columns WHERE object_id = OBJECT_ID('logistics_parcel') AND name = 'shipper_id'"));
        Assert.Equal("nvarchar", Scalar(c, "SELECT TYPE_NAME(user_type_id) FROM sys.columns WHERE object_id = OBJECT_ID('logistics_parcel') AND name = 'territory_id'"));
        Assert.Equal("Latin1_General_100_BIN2", Scalar(c, "SELECT collation_name FROM sys.columns WHERE object_id = OBJECT_ID('logistics_parcel') AND name = 'territory_id'"));

        var shipper = Scalar(c, "DECLARE @k TABLE (id uniqueidentifier); INSERT INTO logistics_shipper (name) OUTPUT INSERTED.id INTO @k VALUES (N's'); SELECT CONVERT(nvarchar(36), id) FROM @k")!.ToString()!;
        Exec(c, "INSERT INTO logistics_territory (id, name) VALUES (N'NORTH', N't')");
        Exec(c, $"INSERT INTO logistics_parcel (name, shipper_id, territory_id) VALUES (N'p', '{shipper}', N'NORTH')");
        Assert.ThrowsAny<DbException>(() => Exec(c, "INSERT INTO logistics_parcel (name, shipper_id) VALUES (N'p', '00000000-0000-4000-8000-000000000000')"));
        Assert.ThrowsAny<DbException>(() => Exec(c, $"INSERT INTO logistics_parcel (name, shipper_id, territory_id) VALUES (N'p', '{shipper}', N'SOUTH')"));
    }

    [DbFact]
    public void A_uuid_row_inserted_without_an_id_gets_a_distinct_generated_uuid()
    {
        using var db = new TestDb();
        using var c = db.Open();
        Exec(c, Render(db.Provider, Shipper()));
        var ids = new List<Guid>();
        for (var i = 0; i < 200; i++)
            ids.Add((Guid)Scalar(c, "DECLARE @k TABLE (id uniqueidentifier); INSERT INTO logistics_shipper (name) OUTPUT INSERTED.id INTO @k VALUES (N's'); SELECT id FROM @k")!);
        Assert.Equal(200, ids.Distinct().Count());
        Assert.DoesNotContain(Guid.Empty, ids);
        Assert.Equal("uniqueidentifier", Scalar(c, "SELECT TYPE_NAME(user_type_id) FROM sys.columns WHERE object_id = OBJECT_ID('logistics_shipper') AND name = 'id'"));
    }

    [DbFact]
    public void An_assigned_uuid_has_no_default_and_a_duplicate_is_refused()
    {
        using var db = new TestDb();
        using var c = db.Open();
        Exec(c, Render(db.Provider, UuidAssigned()));
        Assert.ThrowsAny<DbException>(() => Exec(c, "INSERT INTO logistics_carrier (name) VALUES (N'c')"));
        const string insert = "INSERT INTO logistics_carrier (id, name) VALUES ('0b0f3a64-7e0c-4f6e-9a3d-2f6f1f0f6a11', N'c')";
        Exec(c, insert);
        Assert.ThrowsAny<DbException>(() => Exec(c, insert));
    }

    [DbFact]
    public void A_string_key_outside_1_to_max_is_refused_and_trailing_spaces_make_a_distinct_key()
    {
        using var db = new TestDb();
        using var c = db.Open();
        Exec(c, Render(db.Provider, Territory()));
        Exec(c, "INSERT INTO logistics_territory (id, name) VALUES (N'A', N'one')");
        Exec(c, $"INSERT INTO logistics_territory (id, name) VALUES (N'{new string('B', 20)}', N'max')");
        Assert.ThrowsAny<DbException>(() => Exec(c, "INSERT INTO logistics_territory (id, name) VALUES (N'', N'empty')"));
        Assert.ThrowsAny<DbException>(() => Exec(c, $"INSERT INTO logistics_territory (id, name) VALUES (N'{new string('C', 21)}', N'long')"));
        Assert.ThrowsAny<DbException>(() => Exec(c, "INSERT INTO logistics_territory (name) VALUES (N'no id')"));
        // DATALENGTH rather than LEN: a key of one space is a key, as on PostgreSQL.
        Exec(c, "INSERT INTO logistics_territory (id, name) VALUES (N' ', N'space')");
        Assert.Equal(3, Scalar(c, "SELECT COUNT(*) FROM logistics_territory"));
    }

    [DbFact]
    public void An_assigned_int_key_must_be_positive()
    {
        using var db = new TestDb();
        using var c = db.Open();
        Exec(c, Render(db.Provider, IntAssigned()));
        Exec(c, "INSERT INTO logistics_code (id, name) VALUES (7, N'seven')");
        Assert.ThrowsAny<DbException>(() => Exec(c, "INSERT INTO logistics_code (id, name) VALUES (0, N'zero')"));
        Assert.ThrowsAny<DbException>(() => Exec(c, "INSERT INTO logistics_code (id, name) VALUES (-3, N'negative')"));
        Assert.ThrowsAny<DbException>(() => Exec(c, "INSERT INTO logistics_code (name) VALUES (N'no id')"));
    }
}
