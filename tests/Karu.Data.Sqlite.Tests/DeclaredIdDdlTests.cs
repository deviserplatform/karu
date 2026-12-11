using System.Data.Common;
using System.Text.RegularExpressions;
using Karu.Data.Schema;
using Karu.Data.Sqlite;
using Karu.Metamodel;
using static Karu.Data.Sqlite.Tests.TestSupport;

namespace Karu.Data.Sqlite.Tests;

/// <summary>add-record-keys D5, task 5.2: the SQLite DDL of each declared id form, run on a real temp database.</summary>
public partial class DeclaredIdDdlTests
{
    [GeneratedRegex("^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$")]
    private static partial Regex CanonicalV4();

    private static KeyDef Key(KeyType type, bool assigned, int? max) => new([FieldDef.ForDeclaredId(type, assigned, max)], KeySource.Declared, type,
        assigned, assigned ? KeyGeneration.None : type == KeyType.Uuid ? KeyGeneration.Default : KeyGeneration.Identity, max);

    private static FieldDef Name() => Field("name", FieldType.String);

    internal static EntityDef IntAssigned() => new("logistics", "Code", [Name()], key: Key(KeyType.Int, true, null));
    internal static EntityDef Shipper() => new("logistics", "Shipper", [Name()], key: Key(KeyType.Uuid, false, null));
    internal static EntityDef UuidAssigned() => new("logistics", "Carrier", [Name()], key: Key(KeyType.Uuid, true, null));
    internal static EntityDef Territory() => new("logistics", "Territory", [Name()], key: Key(KeyType.String, true, 20));

    internal static EntityDef Parcel() => new("logistics", "Parcel",
    [
        Name(),
        new FieldDef("shipper", FieldType.Ref, Naming.ReferenceColumn("shipper"), Label.ForField("logistics", "Parcel", "shipper"), required: true,
            target: new ReferenceTarget("Logistics.Shipper", "logistics_shipper", KeyType: KeyType.Uuid)),
        new FieldDef("territory", FieldType.Ref, Naming.ReferenceColumn("territory"), Label.ForField("logistics", "Parcel", "territory"), required: false,
            target: new ReferenceTarget("Logistics.Territory", "logistics_territory", KeyType: KeyType.String)),
    ]);

    private static string Render(SqliteProvider p, EntityDef entity) =>
        string.Join("\n\n", SchemaOperation.ForNewEntity(entity).Select(p.Ddl.Render)) + "\n";

    private static void Golden(string name, string actual)
    {
        var path = Path.Combine(GoldenDir, name);
        if (Environment.GetEnvironmentVariable("KARU_UPDATE_GOLDEN") == "1") File.WriteAllText(path, actual, new System.Text.UTF8Encoding(false));
        Assert.True(File.Exists(path), $"Missing golden {path}; run with KARU_UPDATE_GOLDEN=1 to create it.");
        Assert.Equal(File.ReadAllBytes(path), System.Text.Encoding.UTF8.GetBytes(actual));
    }

    [Theory]
    [InlineData("int_assigned", "INTEGER PRIMARY KEY CHECK (\"id\" > 0)")]
    [InlineData("uuid", "TEXT NOT NULL PRIMARY KEY DEFAULT (lower(hex(randomblob(4)))")]
    [InlineData("uuid_assigned", "\"id\" TEXT NOT NULL PRIMARY KEY,")]
    [InlineData("string", "TEXT NOT NULL PRIMARY KEY CHECK (length(\"id\") BETWEEN 1 AND 20)")]
    public void Each_form_matches_its_golden(string form, string fragment)
    {
        using var db = new TempDb();
        var entity = form switch
        {
            "int_assigned" => IntAssigned(), "uuid" => Shipper(), "uuid_assigned" => UuidAssigned(), _ => Territory(),
        };
        var actual = Render(db.Provider, entity);
        Golden($"declared_id_{form}.sqlite.sql", actual);
        Assert.Contains(fragment, actual);
    }

    [Fact]
    public void A_reference_to_a_uuid_or_string_key_is_a_text_column_that_references_the_target()
    {
        using var db = new TempDb();
        var actual = Render(db.Provider, Parcel());
        Golden("declared_id_parcel.sqlite.sql", actual);
        Assert.Contains("\"shipper_id\" TEXT NOT NULL REFERENCES \"logistics_shipper\" (\"id\")", actual);
        Assert.Contains("\"territory_id\" TEXT REFERENCES \"logistics_territory\" (\"id\")", actual);

        using var c = db.Open();
        Exec(c, Render(db.Provider, Shipper()));
        Exec(c, Render(db.Provider, Territory()));
        Exec(c, actual);
        Assert.Equal("TEXT", Scalar(c, "SELECT type FROM pragma_table_info('logistics_parcel') WHERE name = 'shipper_id'"));
        Assert.Equal("TEXT", Scalar(c, "SELECT type FROM pragma_table_info('logistics_parcel') WHERE name = 'territory_id'"));
        Assert.Equal("logistics_shipper", Scalar(c, "SELECT \"table\" FROM pragma_foreign_key_list('logistics_parcel') WHERE \"from\" = 'shipper_id'"));
        Assert.Equal("logistics_territory", Scalar(c, "SELECT \"table\" FROM pragma_foreign_key_list('logistics_parcel') WHERE \"from\" = 'territory_id'"));

        var shipper = (string)Scalar(c, "INSERT INTO logistics_shipper (name) VALUES ('s') RETURNING id")!;
        Exec(c, "INSERT INTO logistics_territory (id, name) VALUES ('NORTH', 't')");
        Exec(c, $"INSERT INTO logistics_parcel (name, shipper_id, territory_id) VALUES ('p', '{shipper}', 'NORTH')");
        Assert.ThrowsAny<DbException>(() => Exec(c, "INSERT INTO logistics_parcel (name, shipper_id) VALUES ('p', 'no-such-shipper')"));
    }

    [Fact]
    public void A_uuid_row_inserted_without_an_id_gets_a_lowercase_version_4_uuid()
    {
        using var db = new TempDb();
        using var c = db.Open();
        Exec(c, Render(db.Provider, Shipper()));
        var ids = new List<string>();
        for (var i = 0; i < 200; i++) ids.Add((string)Scalar(c, "INSERT INTO logistics_shipper (name) VALUES ('s') RETURNING id")!);
        Assert.Equal(200, ids.Distinct().Count());
        foreach (var id in ids)
        {
            Assert.Matches(CanonicalV4(), id);
            Assert.Equal('4', id.Replace("-", "")[12]); // the 13th hex digit
            Assert.Contains(id.Replace("-", "")[16], "89ab"); // the 17th
            Assert.Equal(id.ToLowerInvariant(), id);
        }
        Assert.Equal(200L, Scalar(c, "SELECT COUNT(*) FROM logistics_shipper"));
    }

    [Fact]
    public void An_assigned_uuid_has_no_default_and_a_duplicate_is_refused()
    {
        using var db = new TempDb();
        using var c = db.Open();
        Exec(c, Render(db.Provider, UuidAssigned()));
        Assert.ThrowsAny<DbException>(() => Exec(c, "INSERT INTO logistics_carrier (name) VALUES ('c')"));
        const string insert = "INSERT INTO logistics_carrier (id, name) VALUES ('0b0f3a64-7e0c-4f6e-9a3d-2f6f1f0f6a11', 'c')";
        Exec(c, insert);
        Assert.ThrowsAny<DbException>(() => Exec(c, insert));
    }

    [Fact]
    public void A_string_key_outside_1_to_max_is_refused_by_the_check()
    {
        using var db = new TempDb();
        using var c = db.Open();
        Exec(c, Render(db.Provider, Territory()));
        Exec(c, "INSERT INTO logistics_territory (id, name) VALUES ('A', 'one')");
        Exec(c, $"INSERT INTO logistics_territory (id, name) VALUES ('{new string('B', 20)}', 'max')");
        Assert.ThrowsAny<DbException>(() => Exec(c, "INSERT INTO logistics_territory (id, name) VALUES ('', 'empty')"));
        Assert.ThrowsAny<DbException>(() => Exec(c, $"INSERT INTO logistics_territory (id, name) VALUES ('{new string('C', 21)}', 'long')"));
        Assert.ThrowsAny<DbException>(() => Exec(c, "INSERT INTO logistics_territory (name) VALUES ('no id')"));
        Assert.Equal(2L, Scalar(c, "SELECT COUNT(*) FROM logistics_territory"));
    }

    [Fact]
    public void An_assigned_int_key_must_be_positive()
    {
        using var db = new TempDb();
        using var c = db.Open();
        Exec(c, Render(db.Provider, IntAssigned()));
        Exec(c, "INSERT INTO logistics_code (id, name) VALUES (7, 'seven')");
        Assert.ThrowsAny<DbException>(() => Exec(c, "INSERT INTO logistics_code (id, name) VALUES (0, 'zero')"));
        Assert.ThrowsAny<DbException>(() => Exec(c, "INSERT INTO logistics_code (id, name) VALUES (-3, 'negative')"));
    }

    [Fact]
    public void The_default_id_is_unchanged()
    {
        var mapper = new SqliteTypeMapper();
        Assert.Equal("INTEGER PRIMARY KEY", mapper.ColumnType(FieldDef.PlatformId));
    }
}
