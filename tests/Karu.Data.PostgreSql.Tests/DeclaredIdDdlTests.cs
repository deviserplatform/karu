using System.Data.Common;
using System.Text.RegularExpressions;
using Karu.Data.Schema;
using Karu.Metamodel;
using static Karu.Data.PostgreSql.Tests.TestSupport;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>add-record-keys D5, task 5.2: the PostgreSQL DDL of each declared id form, run in a <see cref="PgSchema"/>.</summary>
public partial class DeclaredIdDdlTests
{
    [GeneratedRegex("^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$")]
    private static partial Regex CanonicalV4();

    private static KeyDef Key(KeyType type, bool assigned, int? max) => new([FieldDef.ForDeclaredId(type, assigned, max)], KeySource.Declared, type,
        assigned, assigned ? KeyGeneration.None : type == KeyType.Uuid ? KeyGeneration.Default : KeyGeneration.Identity, max);

    private static FieldDef Name() => Field("name", FieldType.String);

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
            target: new ReferenceTarget("Logistics.Territory", "logistics_territory", KeyType: KeyType.String)),
    ]);

    private static string Render(PostgreSqlProvider p, EntityDef entity) =>
        string.Join("\n\n", SchemaOperation.ForNewEntity(entity).Select(p.Ddl.Render)) + "\n";

    [Theory]
    [InlineData("int_assigned", "\"id\" bigint PRIMARY KEY CHECK (\"id\" > 0)")]
    [InlineData("uuid", "\"id\" uuid PRIMARY KEY DEFAULT gen_random_uuid()")]
    [InlineData("uuid_assigned", "\"id\" uuid PRIMARY KEY,")]
    [InlineData("string", "\"id\" text COLLATE \"C\" PRIMARY KEY CHECK (length(\"id\") BETWEEN 1 AND 20)")]
    public void Each_form_matches_its_golden_without_a_server(string form, string fragment)
    {
        var entity = form switch
        {
            "int_assigned" => IntAssigned(), "uuid" => Shipper(), "uuid_assigned" => UuidAssigned(), _ => Territory(),
        };
        var actual = Render(new PostgreSqlProvider(null), entity);
        AssertGolden($"declared_id_{form}.postgresql.sql", actual);
        Assert.Contains(fragment, actual);
    }

    [Fact]
    public void A_reference_to_a_uuid_or_string_key_has_the_target_type_without_a_server()
    {
        var actual = Render(new PostgreSqlProvider(null), Parcel());
        AssertGolden("declared_id_parcel.postgresql.sql", actual);
        Assert.Contains("\"shipper_id\" uuid NOT NULL REFERENCES \"logistics_shipper\" (\"id\")", actual);
        Assert.Contains("\"territory_id\" text COLLATE \"C\" REFERENCES \"logistics_territory\" (\"id\")", actual);
    }

    [PostgresFact]
    public void References_have_the_matching_column_type_and_work_on_a_real_database()
    {
        using var schema = new PgSchema();
        using var c = schema.Open();
        foreach (var e in new[] { Shipper(), Territory(), Parcel() }) Exec(c, Render(schema.Provider, e));
        Assert.Equal("uuid", Scalar(c, $"SELECT data_type FROM information_schema.columns WHERE table_schema = '{schema.Name}' AND table_name = 'logistics_parcel' AND column_name = 'shipper_id'"));
        Assert.Equal("text", Scalar(c, $"SELECT data_type FROM information_schema.columns WHERE table_schema = '{schema.Name}' AND table_name = 'logistics_parcel' AND column_name = 'territory_id'"));
        Assert.Equal("C", Scalar(c, $"SELECT collation_name FROM information_schema.columns WHERE table_schema = '{schema.Name}' AND table_name = 'logistics_parcel' AND column_name = 'territory_id'"));

        var shipper = Scalar(c, "INSERT INTO logistics_shipper (name) VALUES ('s') RETURNING id::text")!.ToString()!;
        Exec(c, "INSERT INTO logistics_territory (id, name) VALUES ('NORTH', 't')");
        Exec(c, $"INSERT INTO logistics_parcel (name, shipper_id, territory_id) VALUES ('p', '{shipper}', 'NORTH')");
        Assert.ThrowsAny<DbException>(() => Exec(c, "INSERT INTO logistics_parcel (name, shipper_id) VALUES ('p', '00000000-0000-4000-8000-000000000000')"));
    }

    [PostgresFact]
    public void A_uuid_row_inserted_without_an_id_gets_a_lowercase_version_4_uuid()
    {
        using var schema = new PgSchema();
        using var c = schema.Open();
        Exec(c, Render(schema.Provider, Shipper()));
        var ids = new List<string>();
        for (var i = 0; i < 200; i++) ids.Add(Scalar(c, "INSERT INTO logistics_shipper (name) VALUES ('s') RETURNING id::text")!.ToString()!);
        Assert.Equal(200, ids.Distinct().Count());
        foreach (var id in ids)
        {
            Assert.Matches(CanonicalV4(), id);
            Assert.Equal('4', id.Replace("-", "")[12]); // the 13th hex digit
            Assert.Contains(id.Replace("-", "")[16], "89ab"); // the 17th
        }
        Assert.Equal("uuid", Scalar(c, $"SELECT data_type FROM information_schema.columns WHERE table_schema = '{schema.Name}' AND table_name = 'logistics_shipper' AND column_name = 'id'"));
    }

    [PostgresFact]
    public void An_assigned_uuid_has_no_default_and_a_duplicate_is_refused()
    {
        using var schema = new PgSchema();
        using var c = schema.Open();
        Exec(c, Render(schema.Provider, UuidAssigned()));
        Assert.ThrowsAny<DbException>(() => Exec(c, "INSERT INTO logistics_carrier (name) VALUES ('c')"));
        const string insert = "INSERT INTO logistics_carrier (id, name) VALUES ('0b0f3a64-7e0c-4f6e-9a3d-2f6f1f0f6a11', 'c')";
        Exec(c, insert);
        Assert.ThrowsAny<DbException>(() => Exec(c, insert));
    }

    [PostgresFact]
    public void A_string_key_outside_1_to_max_is_refused_by_the_check()
    {
        using var schema = new PgSchema();
        using var c = schema.Open();
        Exec(c, Render(schema.Provider, Territory()));
        Exec(c, "INSERT INTO logistics_territory (id, name) VALUES ('A', 'one')");
        Exec(c, $"INSERT INTO logistics_territory (id, name) VALUES ('{new string('B', 20)}', 'max')");
        Assert.ThrowsAny<DbException>(() => Exec(c, "INSERT INTO logistics_territory (id, name) VALUES ('', 'empty')"));
        Assert.ThrowsAny<DbException>(() => Exec(c, $"INSERT INTO logistics_territory (id, name) VALUES ('{new string('C', 21)}', 'long')"));
        Assert.ThrowsAny<DbException>(() => Exec(c, "INSERT INTO logistics_territory (name) VALUES ('no id')"));
        Assert.Equal(2L, Scalar(c, "SELECT COUNT(*) FROM logistics_territory"));
    }

    [PostgresFact]
    public void An_assigned_int_key_must_be_positive()
    {
        using var schema = new PgSchema();
        using var c = schema.Open();
        Exec(c, Render(schema.Provider, IntAssigned()));
        Exec(c, "INSERT INTO logistics_code (id, name) VALUES (7, 'seven')");
        Assert.ThrowsAny<DbException>(() => Exec(c, "INSERT INTO logistics_code (id, name) VALUES (0, 'zero')"));
        Assert.ThrowsAny<DbException>(() => Exec(c, "INSERT INTO logistics_code (id, name) VALUES (-3, 'negative')"));
    }

    [Fact]
    public void The_default_id_is_unchanged()
    {
        Assert.Equal("bigint GENERATED BY DEFAULT AS IDENTITY PRIMARY KEY", new PostgreSqlTypeMapper().ColumnType(FieldDef.PlatformId));
    }
}
