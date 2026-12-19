using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Karu.Metamodel;
using Karu.Model;

namespace Karu.Metamodel.Tests;

public class KeyDefTests
{
    static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Karu.slnx not found");
    }

    // Hash of the JSON that JsonSerializer.Serialize gives the samples/backoffice metamodel before add-record-keys
    // (commit 5bb22e0). A change to this hash means the metamodel JSON of the greenfield sample is no longer identical.
    // add-sqlserver-sample-and-ci: the pinned value moved once, for the sample's third data source (the `sqlserver` entry
    // and its BrandSummary.sqlserver.sql file); the rest of the JSON is byte-identical (187820 -> 189565 characters).
    const string BackofficeJsonSha256 = "baa1d2818b09ce7e2f85b763691364f71da95502d7a45e5b9aa88ea78c5b4529";
    const int BackofficeJsonLength = 189565;

    static readonly Label IdLabel = new("id", "Id");

    static EntityDef Entity(string name, KeyDef? key = null, EntityStorage? storage = null, FieldDef? id = null, string? table = null) =>
        new("shop", name, [], key: key, storage: storage, id: id, table: table);

    [Fact]
    public void The_backoffice_metamodel_JSON_is_unchanged()
    {
        var build = MetamodelBuilder.Build(Path.Combine(Root(), "samples", "backoffice"));
        Assert.False(build.HasErrors);
        var json = JsonSerializer.Serialize(build.Model);
        Assert.Equal(BackofficeJsonLength, json.Length);
        Assert.Equal(BackofficeJsonSha256, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))).ToLowerInvariant());
        Assert.DoesNotContain("KeyType", json);
    }

    [Fact]
    public void An_entity_without_a_key_gets_the_surrogate()
    {
        var e = Entity("Product");
        Assert.Same(FieldDef.PlatformId, e.Fields[0]);
        Assert.Equal(KeySource.Surrogate, e.Key.Source);
        Assert.Equal(KeyType.Int, e.Key.Type);
        Assert.False(e.Key.Assigned);
        Assert.Equal(KeyGeneration.Identity, e.Key.Generation);
        Assert.Null(e.Key.MaxLength);
        Assert.Same(e.Id, e.Key.Single);
        Assert.Same(FieldDef.PlatformId, e.Id);
        Assert.Same(FieldDef.PlatformId, KeyDef.Surrogate(FieldDef.PlatformId).Single);
        Assert.Equal(KeyType.Int, FieldDef.PlatformId.KeyType);
    }

    [Fact]
    public void A_declared_uuid_key_is_held_as_given()
    {
        var id = FieldDef.ForDeclaredId(KeyType.Uuid, assigned: false, max: null);
        var key = new KeyDef([id], KeySource.Declared, KeyType.Uuid, false, KeyGeneration.Default, null);
        var e = Entity("Document", key);
        Assert.Same(key, e.Key);
        Assert.Same(id, e.Id);
        Assert.Same(id, e.Fields[0]);
        Assert.Equal("deletedAt", e.Fields[1].Name);
        Assert.Equal(KeyType.Uuid, e.Id.KeyType);
        Assert.Equal("id", e.Id.Column);
        Assert.True(e.Id.ReadOnly);
        Assert.Equal(FieldType.Id, e.Id.Type);
    }

    [Fact]
    public void A_declared_assigned_string_key_keeps_its_max_in_the_field()
    {
        var id = FieldDef.ForDeclaredId(KeyType.String, assigned: true, max: 20);
        var key = new KeyDef([id], KeySource.Declared, KeyType.String, true, KeyGeneration.None, 20);
        var e = Entity("Territory", key);
        Assert.True(e.Key.Assigned);
        Assert.Equal(20, e.Key.MaxLength);
        Assert.Equal(KeyGeneration.None, e.Key.Generation);
        Assert.Equal(20m, e.Id.Max);
        Assert.False(e.Id.ReadOnly);
        Assert.Equal(KeyType.String, e.Id.KeyType);
    }

    [Fact]
    public void A_declared_assigned_int_key_is_held_as_given()
    {
        var id = FieldDef.ForDeclaredId(KeyType.Int, assigned: true, max: null);
        var key = new KeyDef([id], KeySource.Declared, KeyType.Int, true, KeyGeneration.None, null);
        var e = Entity("Country", key);
        Assert.Same(key, e.Key);
        Assert.Null(e.Id.Max);
        Assert.False(e.Id.ReadOnly);
        Assert.Equal(KeyType.Int, e.Id.KeyType);
    }

    [Fact]
    public void A_declared_id_serializes_with_the_entity_but_not_its_key_type()
    {
        var id = FieldDef.ForDeclaredId(KeyType.Uuid, false, null);
        var e = Entity("Document", new KeyDef([id], KeySource.Declared, KeyType.Uuid, false, KeyGeneration.Default, null));
        var json = JsonSerializer.Serialize(e);
        Assert.DoesNotContain("KeyType", json);
        Assert.DoesNotContain("\"Source\"", json);
        Assert.DoesNotContain("\"Generation\"", json);
    }

    [Fact]
    public void ForDeclaredId_uses_a_custom_column_and_physical_type()
    {
        var id = FieldDef.ForDeclaredId(KeyType.String, true, 8, "TerritoryCode", "varchar(8)");
        Assert.Equal("TerritoryCode", id.Column);
        Assert.Equal("varchar(8)", id.PhysicalType);
        Assert.Equal(KeyType.String, id.KeyType);
    }

    [Fact]
    public void ForMappedId_takes_an_optional_key_type()
    {
        Assert.Equal(KeyType.Int, FieldDef.ForMappedId("id").KeyType);
        var uuid = FieldDef.ForMappedId("Guid", "uuid", KeyType.Uuid);
        Assert.Equal(KeyType.Uuid, uuid.KeyType);
        Assert.True(uuid.ReadOnly);
        Assert.Equal("uuid", uuid.PhysicalType);
    }

    [Fact]
    public void Only_an_id_field_has_a_key_type()
    {
        Assert.Throws<ArgumentException>(() =>
            new FieldDef("code", FieldType.String, "code", new Label("code", "Code"), keyType: KeyType.String));
    }

    [Fact]
    public void A_mapped_entity_without_a_key_derives_it_from_its_id_and_storage()
    {
        var storage = EntityStorage.Managed with { Mode = StorageMode.Mapped, KeyGeneration = KeyGeneration.None };
        var id = FieldDef.ForMappedId("TerritoryCode", "varchar(20)", KeyType.String);
        var e = Entity("Territory", storage: storage, id: id, table: "Territories");
        Assert.Equal(KeySource.Declared, e.Key.Source);
        Assert.Equal(KeyType.String, e.Key.Type);
        Assert.True(e.Key.Assigned);
        Assert.Equal(KeyGeneration.None, e.Key.Generation);
        Assert.Same(id, e.Id);
        Assert.Same(id, e.Key.Single);

        var generated = Entity("Order", storage: EntityStorage.Managed with { Mode = StorageMode.Mapped }, id: FieldDef.ForMappedId("OrderID"), table: "Orders");
        Assert.Equal(KeyType.Int, generated.Key.Type);
        Assert.False(generated.Key.Assigned);
        Assert.Equal(KeyGeneration.Identity, generated.Key.Generation);
    }

    [Fact]
    public void The_key_of_a_mapped_entity_must_be_its_id()
    {
        var storage = EntityStorage.Managed with { Mode = StorageMode.Mapped };
        var id = FieldDef.ForMappedId("OrderID");
        var other = FieldDef.ForDeclaredId(KeyType.Uuid, false, null, "Guid");
        var key = new KeyDef([other], KeySource.Declared, KeyType.Uuid, false, KeyGeneration.Default, null);
        Assert.Throws<ArgumentException>(() => Entity("Order", key, storage, id, "Orders"));
    }

    [Fact]
    public void A_key_needs_one_part_named_id()
    {
        var two = new KeyDef([FieldDef.PlatformId, FieldDef.PlatformId], KeySource.Declared, KeyType.Int, false, KeyGeneration.Identity, null);
        Assert.Throws<ArgumentException>(() => Entity("A", two));
        var name = new FieldDef("code", FieldType.String, "code", new Label("code", "Code"));
        Assert.Throws<ArgumentException>(() => Entity("A", new KeyDef([name], KeySource.Declared, KeyType.String, true, KeyGeneration.None, 5)));
        Assert.Throws<InvalidOperationException>(() => two.Single);
    }

    static EntityDef Child(KeyDef? key) => new("shop", "OrderLine", [],
        owner: new OwnerDef("Shop.Order", "lines"),
        ownerField: FieldDef.ForOwner("shop", "OrderLine", "Order", new ReferenceTarget("Shop.Order", "shop_order")),
        key: key);

    [Theory]
    [InlineData(KeyType.Int)]
    [InlineData(KeyType.Uuid)]
    [InlineData(KeyType.String)]
    public void A_child_entity_cannot_have_an_assigned_key(KeyType type)
    {
        var id = FieldDef.ForDeclaredId(type, assigned: true, max: type == KeyType.String ? 10 : null);
        var ex = Assert.Throws<ArgumentException>(() =>
            Child(new KeyDef([id], KeySource.Declared, type, true, KeyGeneration.None, type == KeyType.String ? 10 : null)));
        Assert.Equal("Child entity OrderLine cannot have an assigned key", ex.Message);
    }

    [Theory]
    [InlineData(KeyType.Int, KeyGeneration.Identity)]
    [InlineData(KeyType.Uuid, KeyGeneration.Default)]
    public void A_child_entity_may_have_a_generated_key(KeyType type, KeyGeneration generation)
    {
        var id = FieldDef.ForDeclaredId(type, assigned: false, max: null);
        var e = Child(new KeyDef([id], KeySource.Declared, type, false, generation, null));
        Assert.Same(id, e.Id);
        Assert.True(e.IsChild);
        Assert.Equal("order", e.Fields[2].Name);
    }

    [Fact]
    public void A_child_entity_without_a_key_gets_the_surrogate() =>
        Assert.Equal(KeySource.Surrogate, Child(null).Key.Source);

    [Fact]
    public void ReferenceTarget_key_type_defaults_to_int_and_is_omitted_from_the_JSON_then()
    {
        var target = new ReferenceTarget("Shop.Product", "shop_product");
        Assert.Equal(KeyType.Int, target.KeyType);
        Assert.DoesNotContain("KeyType", JsonSerializer.Serialize(target));
        var uuid = new ReferenceTarget("Shop.Document", "shop_document", KeyType: KeyType.Uuid);
        Assert.Equal(KeyType.Uuid, uuid.KeyType);
        Assert.Contains("KeyType", JsonSerializer.Serialize(uuid));
        // the older positional form still compiles and keeps its meaning
        var mapped = new ReferenceTarget("Shop.Order", "Orders", "dbo", "OrderID", true);
        Assert.Equal(KeyType.Int, mapped.KeyType);
        Assert.NotEqual(target, uuid);
    }

    [Fact]
    public void A_reference_field_may_target_a_uuid_or_string_key()
    {
        foreach (var type in new[] { KeyType.Uuid, KeyType.String })
        {
            var f = new FieldDef("doc", FieldType.Ref, "doc_id", new Label("doc", "Doc"),
                target: new ReferenceTarget("Shop.Document", "shop_document", KeyType: type));
            Assert.Equal(type, f.Target!.KeyType);
            Assert.Equal(KeyType.Int, f.KeyType); // the field is a reference, not an id
        }
    }
}
