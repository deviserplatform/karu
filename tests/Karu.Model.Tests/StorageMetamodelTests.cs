using Karu.Metamodel;
using Karu.Model.Diagnostics;

namespace Karu.Model.Tests;

/// <summary>The metamodel of mapped entities (add-storage-mapping group 3): names, keys, physical types and references
/// built from the storage-metamodel-* fixtures. Their rules are checked by the generic fixture test.</summary>
public class StorageMetamodelTests
{
    static AppModel Build(string fixture)
    {
        var build = MetamodelBuilder.Build(Path.Combine(TestPaths.Fixtures, fixture));
        Assert.DoesNotContain(build.Diagnostics, d => d.Severity == Severity.Error);
        return build.Model!;
    }

    static AppModel Sqlite() => Build("storage-metamodel-sqlite");
    static AppModel Postgres() => Build("storage-metamodel-postgres");

    [Fact]
    public void Mapped_product_takes_names_from_the_storage_file()
    {
        var product = Sqlite().FindEntity("Sales.Product")!;
        Assert.True(product.IsMapped);
        Assert.Equal("products", product.Table);
        Assert.Null(product.Schema);
        Assert.Equal(["id", "name", "category", "unitPrice"], product.Fields.Select(f => f.Name));
        Assert.Equal(["product_id", "product_name", "category_id", "unit_price"], product.Columns.Select(c => c.Column));
        Assert.Equal(new SoftDeleteDef(SoftDeleteKind.Flag, "is_deleted"), product.SoftDelete);
        Assert.Equal((KeyGeneration.Default, DeleteMode.Soft, false), (product.Storage.KeyGeneration, product.Storage.DeleteMode, product.ReadOnly));
        Assert.False(product.HasDeletedAt);
        Assert.Throws<InvalidOperationException>(() => product.DeletedAt);
        Assert.Equal("sqlite", product.Storage.Dialect);
    }

    [Fact]
    public void Order_is_mapped_without_deleted_at_and_keeps_its_case()
    {
        var order = Sqlite().FindEntity("Sales.Order")!;
        Assert.Equal(("Orders", "OrderID"), (order.Table, order.Id.Column));
        Assert.Equal(["id", "customer", "employee", "orderDate"], order.Fields.Select(f => f.Name));
        Assert.Equal(["OrderID", "CustomerID", "EmployeeID", "OrderDate"], order.Columns.Select(c => c.Column));
        Assert.DoesNotContain(order.Fields, f => f.Name == "deletedAt");
        Assert.Equal(("TIMESTAMP", FieldType.DateTime), (order.Field("orderDate")!.PhysicalType, order.Field("orderDate")!.Type));
        Assert.Equal((KeyGeneration.Identity, DeleteMode.Hard, SoftDeleteKind.None), (order.Storage.KeyGeneration, order.Storage.DeleteMode, order.SoftDelete.Kind));
        Assert.True(order.IsAggregate);
    }

    [Fact]
    public void Invoice_has_a_timestamp_soft_delete()
    {
        var invoice = Sqlite().FindEntity("Sales.Invoice")!;
        Assert.Equal(new SoftDeleteDef(SoftDeleteKind.Timestamp, "CancelledAt", "TIMESTAMP"), invoice.SoftDelete);
        Assert.Equal(DeleteMode.Soft, invoice.Storage.DeleteMode);
        Assert.Equal(["InvoiceID", "NoteID", "Total"], invoice.Columns.Select(c => c.Column));
    }

    [Fact]
    public void Id_types_widths_and_generation()
    {
        var model = Sqlite();
        var category = model.FindEntity("Sales.Category")!;
        Assert.Equal(("category_id", "smallint", 16), (category.Id.Column, category.Id.PhysicalType, category.Id.IntegerWidth));
        Assert.Equal(DeleteMode.Hard, category.Storage.DeleteMode);
        Assert.Equal(32, model.FindEntity("Sales.Customer")!.Id.IntegerWidth);
        Assert.Equal(64, model.FindEntity("Sales.Product")!.Id.IntegerWidth);
        Assert.Equal(64, model.FindEntity("Sales.Order")!.Id.IntegerWidth);
        Assert.Equal(KeyGeneration.None, model.FindEntity("Sales.Employee")!.Storage.KeyGeneration);
    }

    [Fact]
    public void Value_object_parts_take_their_own_columns()
    {
        var customer = Sqlite().FindEntity("Sales.Customer")!;
        var place = customer.Field("place")!;
        Assert.Equal(["City", "Country"], place.Parts.Select(p => p.Column));
        Assert.Equal(["CustomerID", "CompanyName", "City", "Country"], customer.Columns.Select(c => c.Column));
        Assert.Equal(["RowVersion"], customer.Storage.Ignore);
        Assert.Equal("city", customer.Field("place.city")!.Name);
    }

    [Fact]
    public void Child_has_the_owner_column_from_the_storage_file()
    {
        var item = Sqlite().FindEntity("Sales.OrderItem")!;
        Assert.True(item.IsChild);
        Assert.Equal(["id", "order", "product", "quantity"], item.Fields.Select(f => f.Name));
        Assert.Equal(["order_item_id", "order_id", "product_id", "quantity"], item.Columns.Select(c => c.Column));
        var owner = item.OwnerField!;
        Assert.Equal(("Sales.Order", "Orders", "OrderID", true), (owner.Target!.QualifiedName, owner.Target.Table, owner.Target.KeyColumn, owner.Target.Mapped));
        Assert.Equal("order_id", owner.Column);
    }

    [Fact]
    public void References_carry_the_targets_schema_table_and_key()
    {
        var model = Sqlite();
        var category = model.FindEntity("Sales.Product")!.Field("category")!;
        Assert.Equal(("Sales.Category", "categories", null, "category_id", true), (category.Target!.QualifiedName, category.Target.Table, category.Target.Schema, category.Target.KeyColumn, category.Target.Mapped));
        Assert.Equal("smallint", category.PhysicalType);
        Assert.Equal(16, category.IntegerWidth);

        // A mapped entity pointing at a managed one: derived table, key id.
        var note = model.FindEntity("Sales.Invoice")!.Field("note")!;
        Assert.Equal(("sales_note", "id", false, "NoteID"), (note.Target!.Table, note.Target.KeyColumn, note.Target.Mapped, note.Column));

        // A managed entity pointing at a mapped one: the mapped table and key; its own column stays derived.
        var customer = model.FindEntity("Sales.Note")!.Field("customer")!;
        Assert.Equal(("Customers", "CustomerID", true, "customer_id"), (customer.Target!.Table, customer.Target.KeyColumn, customer.Target.Mapped, customer.Column));
    }

    [Fact]
    public void Managed_entity_in_a_model_with_storage_is_unchanged()
    {
        var note = Sqlite().FindEntity("Sales.Note")!;
        Assert.False(note.IsMapped);
        Assert.Equal("sales_note", note.Table);
        Assert.Equal(["id", "deletedAt", "body", "customer"], note.Fields.Select(f => f.Name));
        Assert.Same(FieldDef.PlatformId, note.Id);
        Assert.Equal(SoftDeleteKind.Platform, note.SoftDelete.Kind);
        Assert.True(note.Allows(StandardAction.Delete));
    }

    [Fact]
    public void Read_only_entity()
    {
        var employee = Sqlite().FindEntity("Sales.Employee")!;
        Assert.True(employee.ReadOnly);
        Assert.False(employee.Allows(StandardAction.Create) || employee.Allows(StandardAction.Update) || employee.Allows(StandardAction.Delete));
        Assert.True(employee.Allows(StandardAction.Read));
    }

    [Fact]
    public void Postgres_schema_physical_types_and_sequence()
    {
        var model = Postgres();
        var customer = model.FindEntity("Sales.Customer")!;
        Assert.Equal(("sales", "Customers", "postgresql"), (customer.Schema, customer.Table, customer.Storage.Dialect));
        Assert.Equal((KeyGeneration.Sequence, "customers_seq"), (customer.Storage.KeyGeneration, customer.Storage.Sequence));
        Assert.Equal(new SoftDeleteDef(SoftDeleteKind.Flag, "IsDeleted", "boolean"), customer.SoftDelete);
        Assert.Equal("IsActive", customer.Field("active")!.Column);

        var order = model.FindEntity("Sales.Order")!;
        Assert.Equal(("sales", "Orders"), (order.Schema, order.Table));
        Assert.Equal(("bigint", 64), (order.Id.PhysicalType, order.Id.IntegerWidth));
        Assert.Equal(new SoftDeleteDef(SoftDeleteKind.Timestamp, "CancelledAt", "timestamp"), order.SoftDelete);
        Assert.Equal(("timestamp", "integer", "numeric", "smallint"),
            (order.Field("shipDate")!.PhysicalType, order.Field("customer")!.PhysicalType, order.Field("total")!.PhysicalType, order.Field("lines")!.PhysicalType));
        Assert.Equal(16, order.Field("lines")!.IntegerWidth);
        Assert.Equal(("sales", "Customers", "CustomerID"), (order.Field("customer")!.Target!.Schema, order.Field("customer")!.Target!.Table, order.Field("customer")!.Target!.KeyColumn));

        var region = model.FindEntity("Sales.Region")!;
        Assert.Equal((null, "regions", "region_id"), (region.Schema, region.Table, region.Id.Column));
        Assert.Equal(KeyGeneration.None, region.Storage.KeyGeneration);
    }

    [Fact]
    public void Mapped_model_serializes_and_managed_entities_keep_their_deleted_at()
    {
        // The formatter compares models through System.Text.Json; a mapped entity has no deletedAt to read.
        var json = System.Text.Json.JsonSerializer.Serialize(Sqlite());
        Assert.Contains("\"OrderID\"", json);
        Assert.Contains("\"deleted_at\"", json);
    }

    [Fact]
    public void Garbage_storage_input_never_throws_in_the_reader()
    {
        // The storage rules report these; the lenient reader must survive them (it runs before the rules in no code path, but
        // must not be the thing that throws).
        var dir = Path.Combine(Path.GetTempPath(), "karu-storage-" + Guid.NewGuid().ToString("N"));
        CopyDirectory(Path.Combine(TestPaths.Fixtures, "storage-metamodel-sqlite"), dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "infra", "storage", "sales.yaml"), """
                dialect: [a, b]
                entities:
                  Category:
                    mode: mapped
                    table: "bad name"
                    id: 5
                    columns:
                      name: [1, 2]
                    softDelete: { column: "a.b", kind: 3 }
                  Customer:
                    mode: mapped
                    id: { column: KARU_x, generate: { sequence: "x y" } }
                    columns: { place: { city: { a: b } }, companyName: { column: 4 } }
                    ignore: [ { a: b } ]
                    owner: [x]
                """);
            var loaded = ModelLoader.Load(dir);
            var index = MetamodelBuilder.ReadStorage(loaded);
            Assert.NotNull(index.For("Sales.Category"));
            Assert.Null(index.For("Sales.Customer")!.IdColumn);
            Assert.Null(index.For("Sales.Category")!.Table);
        }
        finally { Directory.Delete(dir, true); }
    }

    static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (var sub in Directory.GetDirectories(from)) CopyDirectory(sub, Path.Combine(to, Path.GetFileName(sub)));
    }
}
