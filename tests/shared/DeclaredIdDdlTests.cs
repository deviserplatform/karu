using System.Data.Common;
using Karu.Data.Dialect;
using Karu.Data.Schema;
using Karu.Metamodel;
using static Karu.Tests.TestSupport;

namespace Karu.Tests;

/// <summary>add-record-keys D5, task 5.2: what the database does with each declared id form, run on a real database of each
/// provider. The entities are also used by the per-provider DDL golden and type tests (<c>DeclaredIdDdlTestsSpecific</c>).</summary>
public class DeclaredIdDdlTests
{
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

    private static string Render(IDialectProvider p, EntityDef entity) =>
        string.Join("\n\n", SchemaOperation.ForNewEntity(entity).Select(p.Ddl.Render)) + "\n";

    [DbFact]
    public void An_assigned_uuid_has_no_default_and_a_duplicate_is_refused()
    {
        using var db = new TestDb();
        using var c = db.Open();
        Exec(c, Render(db.Provider, UuidAssigned()));
        Assert.ThrowsAny<DbException>(() => Exec(c, "INSERT INTO logistics_carrier (name) VALUES ('c')"));
        const string insert = "INSERT INTO logistics_carrier (id, name) VALUES ('0b0f3a64-7e0c-4f6e-9a3d-2f6f1f0f6a11', 'c')";
        Exec(c, insert);
        Assert.ThrowsAny<DbException>(() => Exec(c, insert));
    }

    [DbFact]
    public void A_string_key_outside_1_to_max_is_refused_by_the_check()
    {
        using var db = new TestDb();
        using var c = db.Open();
        Exec(c, Render(db.Provider, Territory()));
        Exec(c, "INSERT INTO logistics_territory (id, name) VALUES ('A', 'one')");
        Exec(c, $"INSERT INTO logistics_territory (id, name) VALUES ('{new string('B', 20)}', 'max')");
        Assert.ThrowsAny<DbException>(() => Exec(c, "INSERT INTO logistics_territory (id, name) VALUES ('', 'empty')"));
        Assert.ThrowsAny<DbException>(() => Exec(c, $"INSERT INTO logistics_territory (id, name) VALUES ('{new string('C', 21)}', 'long')"));
        Assert.ThrowsAny<DbException>(() => Exec(c, "INSERT INTO logistics_territory (name) VALUES ('no id')"));
        Assert.Equal(2L, Scalar(c, "SELECT COUNT(*) FROM logistics_territory"));
    }

    [DbFact]
    public void An_assigned_int_key_must_be_positive()
    {
        using var db = new TestDb();
        using var c = db.Open();
        Exec(c, Render(db.Provider, IntAssigned()));
        Exec(c, "INSERT INTO logistics_code (id, name) VALUES (7, 'seven')");
        Assert.ThrowsAny<DbException>(() => Exec(c, "INSERT INTO logistics_code (id, name) VALUES (0, 'zero')"));
        Assert.ThrowsAny<DbException>(() => Exec(c, "INSERT INTO logistics_code (id, name) VALUES (-3, 'negative')"));
    }
}
