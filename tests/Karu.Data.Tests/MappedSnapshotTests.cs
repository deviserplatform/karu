using Karu.Data.Migrations;
using Karu.Metamodel;
using Karu.Model;

namespace Karu.Data.Tests;

/// <summary>Mapped entities and the model snapshot (add-storage-mapping 11.1, design D14): mapped entities are left out,
/// a managed reference to a mapped table is a column without a snapshot table, creation order and alter diffs ignore the
/// mapped target, and <see cref="MappedEntities"/> finds a mapped entity that is in a snapshot.</summary>
public sealed class MappedSnapshotTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "karu-data-mappedsnap-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_tmp, true); } catch (IOException) { }
    }

    private static EntityDef Order => MappedReadModelG5.Order;

    private static FieldDef Subject => new("subject", FieldType.String, "subject", Label.ForField("support", "Ticket", "subject"), required: true);

    private static FieldDef OrderRef(bool required = true) =>
        new("order", FieldType.Ref, "order_id", Label.ForField("support", "Ticket", "order"), required: required,
            target: new ReferenceTarget("Sales.Order", "Orders", null, "OrderID", Mapped: true));

    private static EntityDef Ticket(params FieldDef[] extra) => new("support", "Ticket", [Subject, OrderRef(), .. extra]);

    [Fact]
    public void Mapped_entities_are_left_out()
    {
        var snapshot = ModelSnapshot.From([MappedReadModelG5.Customer, Order, Ticket(), MappedReadModelG5.ProductSales]);
        Assert.Equal(["Support.Ticket"], snapshot.Tables.Select(t => t.Entity));
        Assert.DoesNotContain("Orders", snapshot.ToJson().Replace("\"references\": \"Orders\"", ""));
    }

    [Fact]
    public void A_snapshot_of_only_mapped_entities_is_the_empty_snapshot_text()
    {
        Assert.Equal(ModelSnapshot.Empty.ToJson(), ModelSnapshot.From([Order, MappedReadModelG5.Customer]).ToJson());
    }

    [Fact]
    public void A_reference_to_a_mapped_table_is_a_column_that_names_the_table()
    {
        var snapshot = ModelSnapshot.From([Order, Ticket()]);
        var column = Assert.Single(snapshot.Tables[0].Columns, c => c.Name == "order");
        Assert.Equal("Orders", column.References);
        Assert.Equal(snapshot.ToJson(), ModelSnapshot.Parse(snapshot.ToJson()).ToJson());
    }

    [Fact]
    public void Creation_order_ignores_a_mapped_target()
    {
        var ticket = Ticket();
        var r = SnapshotDiff.Compare(ModelSnapshot.Empty, ModelSnapshot.From([Order, ticket]));
        Assert.Empty(r.Unsupported);
        Assert.Equal(["Support.Ticket"], r.NewEntities);
        Assert.Equal(Karu.Data.Schema.SchemaOperation.ForNewEntity(ticket), r.Operations);
    }

    [Fact]
    public void A_table_named_like_a_mapped_one_still_orders_by_the_new_tables_only()
    {
        // Brand is new, Ticket references a mapped table that is not new: Brand then Ticket in declaration order.
        var brand = new EntityDef("catalogue", "Brand", [new("name", FieldType.String, "name", Label.ForField("catalogue", "Brand", "name"), required: true)]);
        var r = SnapshotDiff.Compare(ModelSnapshot.Empty, ModelSnapshot.From([Ticket(), brand, Order]));
        Assert.Equal(["Support.Ticket", "Catalogue.Brand"], r.NewEntities);
    }

    [Fact]
    public void Altering_an_entity_that_references_a_mapped_table_resolves_the_target_from_the_model()
    {
        var old = ModelSnapshot.Parse(ModelSnapshot.From([Order, Ticket()]).ToJson());
        var note = new FieldDef("note", FieldType.String, "note", Label.ForField("support", "Ticket", "note"));
        var r = SnapshotDiff.Compare(old, ModelSnapshot.From([Order, Ticket(note)]));
        Assert.Empty(r.Unsupported);
        Assert.Equal(["Support.Ticket"], r.AlteredEntities);
        var alter = Assert.IsType<Karu.Data.Schema.AlterTable>(Assert.Single(r.Operations));
        var add = Assert.IsType<Karu.Data.Schema.AddColumn>(Assert.Single(alter.Columns));
        Assert.Equal("note", add.Field.Name);
    }

    [Fact]
    public void No_change_to_a_managed_reference_to_a_mapped_table_is_no_alter()
    {
        var old = ModelSnapshot.Parse(ModelSnapshot.From([Order, Ticket()]).ToJson());
        Assert.False(SnapshotDiff.Compare(old, ModelSnapshot.From([Order, Ticket()])).HasChanges);
    }

    [Fact]
    public void OldField_takes_a_target_that_is_not_in_the_snapshot_from_the_current_model()
    {
        var snapshot = ModelSnapshot.Parse(ModelSnapshot.From([Ticket()]).ToJson());
        var column = snapshot.Tables[0].Columns.Single(c => c.Name == "order");
        var current = new ReferenceTarget("Sales.Order", "Orders", null, "OrderID", Mapped: true);

        var resolved = AlterDiff.OldField(column, snapshot, [current]);
        Assert.Equal(current, resolved.Target);
        Assert.Equal("OrderID", resolved.Target!.KeyColumn);
        // Without the current model a mixed-case mapped table name is not a storage name Karu would have created.
        Assert.Throws<ArgumentException>(() => AlterDiff.OldField(column, snapshot));
    }

    private string Model(string storage)
    {
        var root = Path.Combine(_tmp, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "features", "catalogue"));
        Directory.CreateDirectory(Path.Combine(root, "infra", "storage"));
        File.WriteAllText(Path.Combine(root, "app.yaml"), "schemaVersion: 1\nname: shop\nlabel: Shop\nfeatures: [catalogue]\n");
        File.WriteAllText(Path.Combine(root, "infra", "datasources.yaml"), "default: { dialect: sqlite, file: data/shop.db }\n");
        File.WriteAllText(Path.Combine(root, "features", "catalogue", "catalogue.app.yaml"),
            "entities:\n  Brand:\n    fields:\n      name: { type: string, required: true, max: 100 }\n  Tag:\n    fields:\n      label: { type: string, max: 20 }\n");
        File.WriteAllText(Path.Combine(root, "infra", "storage", "catalogue.yaml"), storage);
        var build = MetamodelBuilder.Build(root, [new DialectLimits("sqlite", 15)]);
        Assert.False(build.HasErrors, string.Join(Environment.NewLine, build.Diagnostics));
        return root;
    }

    private AppModel Build(string root) => MetamodelBuilder.Build(root, [new DialectLimits("sqlite", 15)]).Model!;

    private const string BrandMapped = "dialect: sqlite\nentities:\n  Brand:\n    mode: mapped\n    table: catalogue_brand\n    id: { column: id, generate: identity }\n    columns:\n      name: name\n";

    [Fact]
    public void A_mapped_entity_that_is_in_the_snapshot_is_found_by_entity_and_by_table()
    {
        var model = Build(Model(BrandMapped));
        var managed = new EntityDef("catalogue", "Brand", [new("name", FieldType.String, "name", Label.ForField("catalogue", "Brand", "name"), required: true)]);
        var snapshot = ModelSnapshot.From([managed]);
        Assert.Equal(["Catalogue.Brand"], MappedEntities.InSnapshot(snapshot, model).Select(e => e.QualifiedName));
        Assert.Equal("Catalogue.Brand is in migrations/model-snapshot.json and cannot become mapped; a table Karu created stays managed",
            MappedEntities.Refusal(model.Entities.Single(e => e.IsMapped)));
        Assert.Empty(MappedEntities.InSnapshot(ModelSnapshot.Empty, model));
    }

    [Fact]
    public void Refusals_read_the_snapshot_file_and_ignore_a_missing_or_unreadable_one()
    {
        var root = Model(BrandMapped);
        var model = Build(root);
        var path = Path.Combine(root, "migrations", ModelSnapshot.FileName);
        Assert.Empty(MappedEntities.Refusals(path, model));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "not json");
        Assert.Empty(MappedEntities.Refusals(path, model));
        File.WriteAllText(path, ModelSnapshot.From([new EntityDef("catalogue", "Brand",
            [new("name", FieldType.String, "name", Label.ForField("catalogue", "Brand", "name"), required: true)])]).ToJson());
        Assert.Single(MappedEntities.Refusals(path, model));
    }

    [Fact]
    public void OnlyMapped_is_true_for_a_model_with_no_managed_entity()
    {
        Assert.False(MappedEntities.OnlyMapped(Build(Model(BrandMapped))));
        var both = "dialect: sqlite\nentities:\n  Brand:\n    mode: mapped\n    table: catalogue_brand\n    id: { column: id, generate: identity }\n    columns:\n      name: name\n"
            + "  Tag:\n    mode: mapped\n    table: tags\n    id: { column: id, generate: identity }\n    columns:\n      label: label\n";
        Assert.True(MappedEntities.OnlyMapped(Build(Model(both))));
    }
}
