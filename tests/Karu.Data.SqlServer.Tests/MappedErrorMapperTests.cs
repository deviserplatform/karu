using System.Data.Common;
using Karu.Data.Records;
using Karu.Metamodel;
using static Karu.Data.SqlServer.Tests.TestSupport;

namespace Karu.Data.SqlServer.Tests;

/// <summary>Task 5.6 (design D8): the error mapper's catalog lookup of a legacy primary key, whose constraint SQL Server named
/// itself (<c>PK__t__...</c>).</summary>
public class MappedErrorMapperTests
{
    private static FieldDef Key(string column, KeyType type = KeyType.Int, string? physical = null) =>
        new("id", FieldType.Id, column, new Label("id", "Id"), required: true, unique: true, physicalType: physical, mapped: true, keyType: type);

    /// <summary>A mapped entity with an assigned int key over <c>seq_items</c> (primary key <c>PK__seq_item__...</c>).</summary>
    private static readonly EntityDef Item = new("legacy", "SeqItem", [ExistingDbModels.F("SeqItem", "label", FieldType.String, "label", required: true, max: 20)],
        storage: ExistingDbModels.Storage(SoftDeleteDef.None, key: KeyGeneration.None), table: "seq_items", id: Key("item_id", physical: "int"));

    [SqlServerFact]
    public void A_duplicate_assigned_key_on_a_generated_primary_key_name_answers_already_exists()
    {
        using var db = ExistingDbModels.ExtrasDb();
        using (var c = db.Open())
            Assert.DoesNotContain("pk_", Convert.ToString(Scalar(c, "SELECT name FROM sys.key_constraints WHERE parent_object_id = OBJECT_ID(N'seq_items') AND type = 'PK'"))!, StringComparison.Ordinal);
        var service = new RecordService(db.Provider, ExistingDbModels.Model(Item));
        Assert.True(service.Create(Item, ExistingDbModels.Body(new { id = 7, label = "first" })).IsValid);

        var duplicate = service.Create(Item, ExistingDbModels.Body(new { id = 7, label = "second" }));
        var error = Assert.Single(duplicate.Errors);
        Assert.Equal("id", error.Field);
        Assert.Equal("unique", error.Code);
        Assert.Equal("Seq item 7 already exists.", error.Message);

        // The mapper alone: the raw error maps to the key field once it can ask the catalog.
        using var d = db.Open();
        var raw = Assert.ThrowsAny<DbException>(() => Exec(d, "INSERT INTO seq_items (item_id, label) VALUES (7, 'x')"));
        Assert.Equal("id", db.Provider.Errors.TryMapUnique(raw, Item));
        Assert.Null(new SqlServerErrorMapper().TryMapUnique(raw, Item));
    }

    [SqlServerFact]
    public void An_unrelated_unique_constraint_is_not_mapped()
    {
        using var db = ExistingDbModels.ExtrasDb();
        using var c = db.Open();
        // cities.name is UNIQUE under a generated constraint name (UQ__cities__...); the key is the column code.
        var city = new EntityDef("legacy", "City", [ExistingDbModels.F("City", "name", FieldType.String, "name", max: 40)],
            storage: ExistingDbModels.Storage(SoftDeleteDef.None, key: KeyGeneration.None), table: "cities", id: Key("code", KeyType.String));
        Exec(c, "INSERT INTO cities (code, name) VALUES ('a', 'Alpha')");
        var raw = Assert.ThrowsAny<DbException>(() => Exec(c, "INSERT INTO cities (code, name) VALUES ('b', 'Alpha')"));
        Assert.Null(db.Provider.Errors.TryMapUnique(raw, city));
        // The primary key of the same table is the key column's, so a duplicate code is.
        var key = Assert.ThrowsAny<DbException>(() => Exec(c, "INSERT INTO cities (code, name) VALUES ('a', 'Beta')"));
        Assert.Equal("id", db.Provider.Errors.TryMapUnique(key, city));
    }

    [SqlServerFact]
    public void A_primary_key_over_another_column_is_not_the_key_of_the_entity()
    {
        using var db = ExistingDbModels.ExtrasDb();
        using var c = db.Open();
        Exec(c, "CREATE TABLE pair (a int NOT NULL, b int NOT NULL, PRIMARY KEY (a, b))");
        Exec(c, "INSERT INTO pair VALUES (1, 1)");
        var raw = Assert.ThrowsAny<DbException>(() => Exec(c, "INSERT INTO pair VALUES (1, 1)"));
        var entity = new EntityDef("legacy", "Pair", [ExistingDbModels.F("Pair", "b", FieldType.Int, "b")],
            storage: ExistingDbModels.Storage(SoftDeleteDef.None, key: KeyGeneration.None), table: "pair", id: Key("a"));
        Assert.Null(db.Provider.Errors.TryMapUnique(raw, entity));
    }
}
