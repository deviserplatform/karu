using Karu.Data.Migrations;
using Karu.Data.Schema;
using Karu.Metamodel;

namespace Karu.Data.Tests.Migrations;

/// <summary>add-record-keys D5 and tasks 5.1 and 5.3: the snapshot of declared ids, its byte-identical round trip, and the
/// refusal of an id change. Entities are code-built.</summary>
public class DeclaredIdSnapshotTests
{
    const string IdLine = "{ \"name\": \"id\", \"fieldType\": \"id\", \"required\": true, \"unique\": true, \"precision\": 0, \"scale\": 0, \"references\": null";

    static KeyDef Uuid(bool assigned = false) => new([FieldDef.ForDeclaredId(KeyType.Uuid, assigned, null)], KeySource.Declared, KeyType.Uuid,
        assigned, assigned ? KeyGeneration.None : KeyGeneration.Default, null);

    static KeyDef Text(int max) => new([FieldDef.ForDeclaredId(KeyType.String, true, max)], KeySource.Declared, KeyType.String, true, KeyGeneration.None, max);

    static KeyDef AssignedInt() => new([FieldDef.ForDeclaredId(KeyType.Int, true, null)], KeySource.Declared, KeyType.Int, true, KeyGeneration.None, null);

    static FieldDef Name() => new("name", FieldType.String, "name", Label.ForField("logistics", "X", "name"), required: true);

    static EntityDef Entity(string name, KeyDef? key = null, params FieldDef[] extra) =>
        new("logistics", name, [Name(), .. extra], key: key);

    static FieldDef Ref(string name, string target, KeyType keyType) =>
        new(name, FieldType.Ref, Naming.ReferenceColumn(name), Label.ForField("logistics", "X", name), required: false,
            target: new ReferenceTarget("Logistics." + target, Naming.Table("logistics", target), KeyType: keyType));

    static EntityDef Shipper(KeyDef? key = null) => Entity("Shipper", key ?? Uuid());
    static EntityDef Territory(KeyDef? key = null) => Entity("Territory", key ?? Text(20));

    static string IdColumn(EntityDef entity) => ModelSnapshot.From([entity]).ToJson().Split('\n').Single(l => l.Contains("\"name\": \"id\""));

    // ---- 5.1 -------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_uuid_entity_writes_key_uuid_on_its_id_column()
    {
        Assert.Equal($"        {IdLine}, \"key\": \"uuid\" }},", IdColumn(Shipper()));
    }

    [Fact]
    public void An_assigned_string_entity_writes_key_assigned_and_max_in_that_order()
    {
        Assert.Equal($"        {IdLine}, \"key\": \"string\", \"assigned\": true, \"max\": 20 }},", IdColumn(Territory()));
    }

    [Fact]
    public void An_assigned_uuid_and_an_assigned_int_write_their_key_and_assigned()
    {
        Assert.Equal($"        {IdLine}, \"key\": \"uuid\", \"assigned\": true }},", IdColumn(Entity("Shipper", Uuid(assigned: true))));
        Assert.Equal($"        {IdLine}, \"key\": \"int\", \"assigned\": true }},", IdColumn(Entity("Shipper", AssignedInt())));
    }

    [Fact]
    public void The_default_id_and_an_explicit_generated_int_id_write_nothing_extra()
    {
        var generatedInt = new KeyDef([FieldDef.ForDeclaredId(KeyType.Int, false, null)], KeySource.Declared, KeyType.Int, false, KeyGeneration.Identity, null);
        var expected = $"        {IdLine} }},";
        Assert.Equal(expected, IdColumn(Entity("Brand")));
        Assert.Equal(expected, IdColumn(Entity("Brand", generatedInt)));
    }

    [Fact]
    public void A_reference_column_writes_key_only_when_the_target_key_is_not_int()
    {
        var parcel = Entity("Parcel", null, Ref("shipper", "Shipper", KeyType.Uuid), Ref("territory", "Territory", KeyType.String),
            Ref("brand", "Brand", KeyType.Int));
        var lines = ModelSnapshot.From([parcel]).ToJson().Split('\n').Select(l => l.Trim()).ToList();
        Assert.Contains("{ \"name\": \"shipper\", \"fieldType\": \"ref\", \"required\": false, \"unique\": false, \"precision\": 0, \"scale\": 0, " +
            "\"references\": \"logistics_shipper\", \"key\": \"uuid\" },", lines);
        Assert.Contains("{ \"name\": \"territory\", \"fieldType\": \"ref\", \"required\": false, \"unique\": false, \"precision\": 0, \"scale\": 0, " +
            "\"references\": \"logistics_territory\", \"key\": \"string\" },", lines);
        Assert.Contains("{ \"name\": \"brand\", \"fieldType\": \"ref\", \"required\": false, \"unique\": false, \"precision\": 0, \"scale\": 0, " +
            "\"references\": \"logistics_brand\" }", lines);
    }

    [Fact]
    public void An_owner_column_writes_key_before_owner()
    {
        var root = Entity("Parcel", Uuid());
        var target = new ReferenceTarget("Logistics.Parcel", root.Table, KeyType: KeyType.Uuid);
        var child = new EntityDef("logistics", "Item", [Name()], owner: new OwnerDef("Logistics.Parcel", "items"),
            ownerField: FieldDef.ForOwner("logistics", "Item", "Parcel", target));
        var line = ModelSnapshot.From([child]).ToJson().Split('\n').Single(l => l.Contains("\"owner\""));
        Assert.EndsWith("\"references\": \"logistics_parcel\", \"key\": \"uuid\", \"owner\": true },", line.TrimEnd());
    }

    [Fact]
    public void Every_form_parses_back_to_the_same_columns_and_writes_the_same_text()
    {
        var model = new[]
        {
            Shipper(), Territory(), Entity("Carrier", Uuid(assigned: true)), Entity("Code", AssignedInt()), Entity("Brand"),
            Entity("Parcel", null, Ref("shipper", "Shipper", KeyType.Uuid), Ref("territory", "Territory", KeyType.String)),
        };
        var snapshot = ModelSnapshot.From(model);
        var json = snapshot.ToJson();
        var parsed = ModelSnapshot.Parse(json);
        Assert.Equal(json, parsed.ToJson());
        foreach (var (written, read) in snapshot.Tables.Zip(parsed.Tables))
            Assert.Equal(written.Columns, read.Columns);

        var territoryId = parsed.Tables.Single(t => t.Entity == "Logistics.Territory").Columns[0];
        Assert.Equal(("string", true, 20), (territoryId.Key, territoryId.Assigned, territoryId.Max));
        var shipperId = parsed.Tables.Single(t => t.Entity == "Logistics.Shipper").Columns[0];
        Assert.Equal(("uuid", false, (int?)null), (shipperId.Key, shipperId.Assigned, shipperId.Max));
        var parcelShipper = parsed.Tables.Single(t => t.Entity == "Logistics.Parcel").Columns.Single(c => c.Name == "shipper");
        Assert.Equal("uuid", parcelShipper.Key);
    }

    [Fact]
    public void A_snapshot_without_the_new_properties_reads_with_the_defaults()
    {
        var parsed = ModelSnapshot.Parse(ModelSnapshot.From([Entity("Brand")]).ToJson());
        var id = parsed.Tables.Single().Columns[0];
        Assert.Equal((null, false, null), (id.Key, id.Assigned, id.Max));
    }

    [Fact]
    public void Every_committed_snapshot_under_samples_and_tests_round_trips_byte_for_byte()
    {
        var root = RepoRoot();
        var files = new[] { "samples", "tests" }
            .SelectMany(d => Directory.EnumerateFiles(Path.Combine(root, d), ModelSnapshot.FileName, SearchOption.AllDirectories))
            .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(p => p is "bin" or "obj" or "node_modules"))
            .ToList();
        Assert.Contains(files, f => f.EndsWith(Path.Combine("samples", "backoffice", "migrations", ModelSnapshot.FileName), StringComparison.Ordinal));
        Assert.True(files.Count >= 9, $"found only {files.Count} snapshots");
        foreach (var file in files)
        {
            var text = File.ReadAllText(file).Replace("\r\n", "\n");
            Assert.True(text == ModelSnapshot.Parse(text).ToJson(), $"{Path.GetRelativePath(root, file)} does not round trip");
        }
    }

    static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Karu.slnx not found above " + AppContext.BaseDirectory);
    }

    // ---- 5.3 -------------------------------------------------------------------------------------------------------

    static string Refusal(string entity, string old, string @new) =>
        $"Changing the id of {entity} ({old} to {@new}) needs a reviewed data migration; Karu does not generate it.";

    static SnapshotDiffResult Diff(EntityDef[] old, EntityDef[] @new) =>
        SnapshotDiff.Compare(ModelSnapshot.Parse(ModelSnapshot.From(old).ToJson()), ModelSnapshot.From(@new));

    static void AssertRefused(SnapshotDiffResult result, string message)
    {
        Assert.Equal([message], result.Unsupported);
        Assert.Empty(result.Operations);
        Assert.Empty(result.AlteredEntities);
    }

    [Fact]
    public void Int_to_uuid_is_refused()
    {
        AssertRefused(Diff([Entity("Brand")], [Entity("Brand", Uuid())]), Refusal("Logistics.Brand", "int", "uuid"));
    }

    [Fact]
    public void Generated_to_assigned_is_refused()
    {
        AssertRefused(Diff([Entity("Brand", Uuid())], [Entity("Brand", Uuid(assigned: true))]), Refusal("Logistics.Brand", "uuid", "uuid (assigned)"));
        AssertRefused(Diff([Entity("Brand")], [Entity("Brand", AssignedInt())]), Refusal("Logistics.Brand", "int", "int (assigned)"));
    }

    [Fact]
    public void Assigned_to_generated_is_refused()
    {
        AssertRefused(Diff([Territory()], [Entity("Territory", Uuid())]), Refusal("Logistics.Territory", "string (assigned, max 20)", "uuid"));
    }

    [Fact]
    public void A_changed_max_is_refused()
    {
        AssertRefused(Diff([Territory()], [Territory(Text(30))]), Refusal("Logistics.Territory", "string (assigned, max 20)", "string (assigned, max 30)"));
    }

    [Fact]
    public void A_reference_column_whose_target_key_type_changes_is_refused()
    {
        var oldParcel = Entity("Parcel", null, Ref("shipper", "Shipper", KeyType.Int));
        var newParcel = Entity("Parcel", null, Ref("shipper", "Shipper", KeyType.Uuid));
        AssertRefused(Diff([Entity("Shipper"), oldParcel], [Entity("Shipper"), newParcel]), Refusal("Logistics.Parcel.shipper", "int", "uuid"));
    }

    [Fact]
    public void An_unchanged_key_is_no_change_and_a_new_uuid_entity_is_created_normally()
    {
        var same = Diff([Shipper(), Territory()], [Shipper(), Territory()]);
        Assert.Empty(same.Unsupported);
        Assert.Empty(same.Operations);

        var created = Diff([Entity("Brand")], [Entity("Brand"), Shipper(), Entity("Parcel", null, Ref("shipper", "Shipper", KeyType.Uuid))]);
        Assert.Empty(created.Unsupported);
        Assert.Equal(["Logistics.Shipper", "Logistics.Parcel"], created.NewEntities);
        Assert.Equal(2, created.Operations.OfType<CreateTable>().Count());
    }

    [Fact]
    public void The_migration_check_names_the_same_refusal()
    {
        using var dir = new TempFolder();
        File.WriteAllText(Path.Combine(dir.Path, ModelSnapshot.FileName), ModelSnapshot.From([Entity("Brand")]).ToJson());
        var result = MigrationCheck.Check([], dir.Path, ModelSnapshot.From([Entity("Brand", Uuid())]));
        Assert.Contains(Refusal("Logistics.Brand", "int", "uuid"), result.Differences);
        Assert.Contains(MigrationCheck.AddHint, result.Differences);

        File.WriteAllText(Path.Combine(dir.Path, ModelSnapshot.FileName), ModelSnapshot.From([Territory()]).ToJson());
        result = MigrationCheck.Check([], dir.Path, ModelSnapshot.From([Territory(Text(30))]));
        Assert.Contains(Refusal("Logistics.Territory", "string (assigned, max 20)", "string (assigned, max 30)"), result.Differences);

        File.WriteAllText(Path.Combine(dir.Path, ModelSnapshot.FileName), ModelSnapshot.From([Entity("Brand")]).ToJson());
        Assert.True(MigrationCheck.Check([], dir.Path, ModelSnapshot.From([Entity("Brand")])).Matches);
    }

    sealed class TempFolder : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "karu-declaredid-" + Guid.NewGuid().ToString("N"));
        public TempFolder() => Directory.CreateDirectory(Path);
        public void Dispose() { try { Directory.Delete(Path, true); } catch (IOException) { } }
    }
}
