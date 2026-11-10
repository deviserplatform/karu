using Karu.Data.Migrations;
using Karu.Data.Schema;
using Karu.Metamodel;
using static Karu.Data.Tests.Migrations.CustomerModel;

namespace Karu.Data.Tests.Migrations;

/// <summary>value-objects "Billing columns", "Part added", "Value field renamed", "Required part added to rows that
/// exist" and a dropped part (design D7), on code-built models.</summary>
public class ValueObjectMigrationTests
{
    private static ModelSnapshot Committed(params EntityDef[] entities) => ModelSnapshot.Parse(ModelSnapshot.From(entities).ToJson());

    private static SnapshotDiffResult Diff(EntityDef[] old, EntityDef[] @new)
    {
        var r = SnapshotDiff.Compare(Committed(old), ModelSnapshot.From(@new));
        Assert.Empty(r.Unsupported);
        return r;
    }

    private static AlterTable AlterOf(SnapshotDiffResult r, string table) =>
        r.Operations.OfType<AlterTable>().Single(a => a.Entity.Table == table);

    [Fact]
    public void Billing_columns_are_part_columns_with_storage_names()
    {
        var table = ModelSnapshot.From([Customer()]).Tables.Single();
        Assert.Equal(["id", "deletedAt", "number", "name", "billing.line1", "billing.line2", "billing.city"],
            table.Columns.Select(c => c.Name));
        var byName = table.Columns.ToDictionary(c => c.Name);
        Assert.True(byName["billing.line1"].Required);
        Assert.False(byName["billing.line2"].Required);
        Assert.True(byName["billing.city"].Required);
        Assert.All(table.Columns, c => Assert.False(c.Owner));
        Assert.DoesNotContain("owner", ModelSnapshot.From([Customer()]).ToJson());
    }

    [Fact]
    public void Billing_table_has_one_column_per_part()
    {
        var create = Assert.IsType<CreateTable>(SchemaOperation.ForNewEntity(Customer()).First());
        Assert.Equal(["id", "deleted_at", "number", "name", "billing_line1", "billing_line2", "billing_city"],
            create.Entity.Columns.Select(c => c.Column));
        Assert.Equal(["billing_line1", "billing_city"], create.Entity.Columns.Where(c => c.Required && c.Column.StartsWith("billing_")).Select(c => c.Column));
    }

    [Fact]
    public void Optional_value_field_makes_every_part_optional()
    {
        var customer = new EntityDef("customers", "Customer", [Value("Customer", "billing", Address(), required: false)]);
        Assert.All(ModelSnapshot.From([customer]).Tables.Single().Columns.Where(c => c.Name.StartsWith("billing.")), c => Assert.False(c.Required));
    }

    [Fact]
    public void Snapshot_with_value_fields_round_trips()
    {
        var json = ModelSnapshot.From(Aggregate()).ToJson();
        Assert.Contains("\"name\": \"billing.line1\"", json);
        Assert.Equal(json, ModelSnapshot.Parse(json).ToJson());
    }

    [Fact]
    public void Committed_sample_snapshot_round_trips_byte_identically_with_the_owner_key_only_on_the_customer_address_owner_column()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) dir = dir.Parent;
        var json = File.ReadAllText(Path.Combine(dir!.FullName, "samples", "backoffice", "migrations", ModelSnapshot.FileName));
        // Catalogue entities (scripts 0001-0003) carry no owner key; the only one is the child's owner column (script 0004).
        var customers = json.IndexOf("\"entity\": \"Customers.Customer\"", StringComparison.Ordinal);
        Assert.True(customers > 0);
        Assert.DoesNotContain("\"owner\"", json[..customers]);
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Count(json, "\"owner\": true"));
        Assert.Contains("\"references\": \"customers_customer\", \"owner\": true", json);
        Assert.Equal(json, ModelSnapshot.Parse(json).ToJson());
    }

    [Fact]
    public void Part_added_adds_a_column_in_every_table_using_the_value_object()
    {
        var r = Diff(Aggregate(), Aggregate(Address(RegionPart.Optional)));
        Assert.Equal(["Customers.Customer", "Customers.CustomerAddress"], r.AlteredEntities);
        var customer = AlterOf(r, "customers_customer");
        var address = AlterOf(r, "customers_customer_address");
        Assert.Equal("billing_region", Assert.IsType<AddColumn>(Assert.Single(customer.Columns)).Field.Column);
        Assert.Equal("address_region", Assert.IsType<AddColumn>(Assert.Single(address.Columns)).Field.Column);
        Assert.Equal("Customers.Customer: add billing.region", customer.Summary);
        Assert.Empty(r.Review);
        Assert.Empty(customer.CreatedIndexes);
        Assert.Empty(address.CreatedIndexes);
        Assert.Empty(address.DroppedIndexes);
    }

    [Fact]
    public void Value_field_renamed_renames_every_part_column_and_keeps_the_data()
    {
        var r = Diff([Customer()], [Customer(billing: "invoiceAddress", billingRenamedFrom: "billing")]);
        var alter = AlterOf(r, "customers_customer");
        var changes = alter.Columns.OfType<AlterColumn>().ToList();
        Assert.Equal(alter.Columns.Count, changes.Count);
        Assert.Equal(["billing.line1", "billing.line2", "billing.city"], changes.Select(c => c.Old.Name));
        Assert.Equal(["invoiceAddress.line1", "invoiceAddress.line2", "invoiceAddress.city"], changes.Select(c => c.Field.Name));
        Assert.Equal(["invoice_address_line1", "invoice_address_line2", "invoice_address_city"], changes.Select(c => c.Field.Column));
        Assert.All(changes, c => Assert.True(c.IsRename));
        Assert.All(changes, c => Assert.Equal(ConversionKind.Same, c.Conversion.Kind));
        Assert.Empty(r.Warnings);
        Assert.Empty(r.Review);
    }

    [Fact]
    public void Value_field_rename_without_a_hint_drops_and_adds_with_a_possible_rename_warning()
    {
        var r = Diff([Customer()], [Customer(billing: "invoiceAddress")]);
        var alter = AlterOf(r, "customers_customer");
        Assert.Equal(3, alter.Columns.OfType<DropColumn>().Count());
        Assert.Contains(r.Warnings, w => w.Contains("`renamedFrom: billing.city` to invoiceAddress.city"));
    }

    [Fact]
    public void Part_renamed_from_renames_that_part_in_every_table()
    {
        var old = Aggregate(Address(city: "town"));
        var @new = Aggregate(Address(cityRenamedFrom: "town"));
        var r = Diff(old, @new);
        foreach (var (table, field) in new[] { ("customers_customer", "billing"), ("customers_customer_address", "address") })
        {
            var change = Assert.IsType<AlterColumn>(Assert.Single(AlterOf(r, table).Columns));
            Assert.Equal($"{field}.town", change.Old.Name);
            Assert.Equal($"{field}.city", change.Field.Name);
            Assert.Equal($"{(field == "billing" ? "billing" : "address")}_city", change.Field.Column);
            Assert.True(change.IsRename);
        }
        Assert.Empty(r.Warnings);
    }

    [Fact]
    public void Value_and_part_renames_combine()
    {
        var r = Diff([Customer(Address(city: "town"))], [Customer(Address(cityRenamedFrom: "town"), billing: "invoiceAddress", billingRenamedFrom: "billing")]);
        var changes = AlterOf(r, "customers_customer").Columns.OfType<AlterColumn>().ToList();
        Assert.Contains(changes, c => c.Old.Name == "billing.town" && c.Field.Name == "invoiceAddress.city");
        Assert.Equal(3, changes.Count);
        Assert.Empty(r.Warnings);
    }

    [Fact]
    public void Required_part_added_needs_a_reviewed_value_for_existing_rows()
    {
        var r = Diff(Aggregate(), Aggregate(Address(RegionPart.Required)));
        Assert.Equal(
        [
            "Customers.Customer.billing.region: value for existing rows",
            "Customers.CustomerAddress.address.region: value for existing rows",
        ], r.Review);
        var add = AlterOf(r, "customers_customer").Columns.OfType<AddColumn>().Single();
        Assert.IsType<FillReview>(add.Fill);
        Assert.True(add.Field.Required);
    }

    [Fact]
    public void Dropped_part_is_a_drop_with_a_warning()
    {
        var r = Diff(Aggregate(), Aggregate(Address(line2: false)));
        var drop = AlterOf(r, "customers_customer").Columns.OfType<DropColumn>().Single();
        Assert.Equal("billing.line2", drop.Old.Name);
        Assert.Equal("billing_line2", drop.Old.Column);
        Assert.Equal(
        [
            "Customers.Customer.billing.line2: dropped; its data is lost",
            "Customers.CustomerAddress.address.line2: dropped; its data is lost",
        ], r.Warnings);
        Assert.Contains("drop billing.line2 (data lost)", AlterOf(r, "customers_customer").Summary);
    }

    [Fact]
    public void Unchanged_model_has_no_changes()
    {
        Assert.False(SnapshotDiff.Compare(Committed(Aggregate()), ModelSnapshot.From(Aggregate())).HasChanges);
        Assert.False(SnapshotDiff.Compare(Committed(Customer()), ModelSnapshot.From([Customer()])).HasChanges);
    }
}
