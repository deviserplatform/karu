using Karu.Data.Migrations;
using Karu.Data.Schema;
using Karu.Metamodel;
using static Karu.Data.Tests.Migrations.CustomerModel;

namespace Karu.Data.Tests.Migrations;

/// <summary>aggregates "Address table", schema-migrations "Collection added to an existing root", "Field added to a
/// child" and the child refusals (design D7).</summary>
public class ChildTableMigrationTests
{
    private static ModelSnapshot Committed(params EntityDef[] entities) => ModelSnapshot.Parse(ModelSnapshot.From(entities).ToJson());

    [Fact]
    public void Owner_column_is_a_ref_column_marked_owner_in_the_snapshot()
    {
        var table = ModelSnapshot.From(Aggregate()).Tables.Single(t => t.Entity == "Customers.CustomerAddress");
        var owner = Assert.Single(table.Columns, c => c.Owner);
        Assert.Equal(new SnapshotColumn("customer", "ref", true, false, 0, 0, "customers_customer", true), owner);
        Assert.Equal(["id", "deletedAt", "customer", "label", "address.line1", "address.line2", "address.city"],
            table.Columns.Select(c => c.Name));
        Assert.DoesNotContain(ModelSnapshot.From(Aggregate()).Tables.Single(t => t.Entity == "Customers.Customer").Columns, c => c.Owner);
    }

    [Fact]
    public void Snapshot_json_marks_only_the_owner_column_and_round_trips()
    {
        var json = ModelSnapshot.From(Aggregate()).ToJson();
        Assert.Contains("{ \"name\": \"customer\", \"fieldType\": \"ref\", \"required\": true, \"unique\": false, \"precision\": 0, \"scale\": 0, \"references\": \"customers_customer\", \"owner\": true }", json);
        Assert.Single(json.Split("\"owner\"")[1..]);
        var parsed = ModelSnapshot.Parse(json);
        Assert.Equal(json, parsed.ToJson());
        Assert.True(parsed.Tables.Single(t => t.Table == "customers_customer_address").Columns.Single(c => c.Name == "customer").Owner);
        Assert.DoesNotContain(parsed.Tables.Single(t => t.Table == "customers_customer").Columns, c => c.Owner);
    }

    [Fact]
    public void Child_table_is_created_after_its_root_with_owner_column_and_index()
    {
        // Listed child first: reference order still puts the root first.
        var r = SnapshotDiff.Compare(ModelSnapshot.Empty, ModelSnapshot.From([Aggregate()[1], Aggregate()[0]]));
        Assert.Empty(r.Unsupported);
        Assert.Equal(["Customers.Customer", "Customers.CustomerAddress"], r.NewEntities);
        var tables = r.Operations.OfType<CreateTable>().Select(c => c.Entity.Table).ToList();
        Assert.Equal(["customers_customer", "customers_customer_address"], tables);
        var child = r.Operations.OfType<CreateTable>().Last().Entity;
        var owner = child.Columns.Single(c => c.Column == "customer_id");
        Assert.Equal(FieldType.Ref, owner.Type);
        Assert.True(owner.Required);
        Assert.Equal("customers_customer", owner.Target!.Table);
        Assert.Contains(new CreateIndex("customers_customer_address", "customer_id"), r.Operations);
        Assert.Equal("customers_customer_address_customer_id_fkey", AlterDiff.ForeignKeyName("customers_customer_address", "customer_id"));
    }

    [Fact]
    public void Collection_added_to_an_existing_root_creates_only_the_child_table()
    {
        var r = SnapshotDiff.Compare(Committed(Customer()), ModelSnapshot.From(Aggregate()));
        Assert.Empty(r.Unsupported);
        Assert.Equal(["Customers.CustomerAddress"], r.NewEntities);
        Assert.Empty(r.AlteredEntities);
        Assert.Equal("customers_customer_address", Assert.IsType<CreateTable>(r.Operations[0]).Entity.Table);
        Assert.Equal(new CreateIndex("customers_customer_address", "customer_id"), r.Operations[1]);
        Assert.Equal(2, r.Operations.Count);
    }

    [Fact]
    public void Field_added_to_a_child_alters_the_child_and_keeps_the_owner_column_and_index()
    {
        var r = SnapshotDiff.Compare(Committed(Aggregate()), ModelSnapshot.From(Aggregate(note: true)));
        Assert.Empty(r.Unsupported);
        Assert.Equal(["Customers.CustomerAddress"], r.AlteredEntities);
        var alter = Assert.IsType<AlterTable>(Assert.Single(r.Operations));
        Assert.Equal("Customers.CustomerAddress: add note", alter.Summary);
        Assert.Equal("note", Assert.IsType<AddColumn>(Assert.Single(alter.Columns)).Field.Column);
        Assert.Empty(alter.DroppedIndexes);
        Assert.Empty(alter.RenamedIndexes);
        Assert.Empty(alter.CreatedIndexes);
        Assert.Contains(alter.Entity.Columns, c => c.Column == "customer_id");
    }

    [Fact]
    public void Existing_entity_becomes_a_child_is_refused()
    {
        var r = SnapshotDiff.Compare(Committed(Customer(), PlainAddress()), ModelSnapshot.From(Aggregate()));
        Assert.Equal(["Customers.CustomerAddress: an existing entity cannot become a child unless it has a required reference 'customer' to its root"], r.Unsupported);
        Assert.Empty(r.Operations);
    }

    [Fact]
    public void Entity_with_a_required_reference_to_the_root_becomes_a_child_without_touching_that_column()
    {
        var customer = new FieldDef("customer", FieldType.Ref, Naming.ReferenceColumn("customer"), Label.ForField("customers", "CustomerAddress", "customer"),
            required: true, target: new ReferenceTarget("Customers.Customer", "customers_customer"));
        var standalone = new EntityDef("customers", "CustomerAddress", PlainAddress().DeclaredFields.Prepend(customer));
        var r = SnapshotDiff.Compare(Committed(Customer(), standalone), ModelSnapshot.From(Aggregate()));
        Assert.Empty(r.Unsupported);
        Assert.Empty(r.Operations);
    }

    [Fact]
    public void Child_leaving_its_collection_is_refused()
    {
        var r = SnapshotDiff.Compare(Committed(Aggregate()), ModelSnapshot.From([Customer(), PlainAddress()]));
        Assert.Equal(["Customers.CustomerAddress: a child entity cannot leave or change its collection"], r.Unsupported);
        Assert.Empty(r.Operations);
    }

    [Fact]
    public void Child_moving_to_another_root_is_refused()
    {
        var r = SnapshotDiff.Compare(Committed(Aggregate()), ModelSnapshot.From([Customer(withChildren: true), SupplierAddress()]));
        Assert.Equal(["Customers.CustomerAddress: a child entity cannot leave or change its collection"], r.Unsupported);
    }

    [Fact]
    public void Supported_change_beside_a_refused_one_blocks_everything()
    {
        var withNote = new EntityDef("customers", "Customer", Customer().DeclaredFields.Append(
            new FieldDef("ean", FieldType.String, "ean", Label.ForField("customers", "Customer", "ean"))));
        var r = SnapshotDiff.Compare(Committed(Customer(), PlainAddress()),
            ModelSnapshot.From([withNote, CustomerAddress()]));
        Assert.Equal(["Customers.CustomerAddress: an existing entity cannot become a child unless it has a required reference 'customer' to its root"], r.Unsupported);
        Assert.Empty(r.Operations);
        Assert.Empty(r.AlteredEntities);
    }
}
