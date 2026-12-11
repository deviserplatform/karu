using Karu.Metamodel;
using Karu.Model.Diagnostics;
using Karu.Model.Format;

namespace Karu.Model.Tests;

/// <summary>samples/legacy-orders (add-storage-mapping group 4, design D15): the model loads with no diagnostics and every
/// model file is formatted. The metamodel has nine mapped entities.</summary>
public class LegacyOrdersSampleTests
{
    static readonly string Sample = Path.GetFullPath(Path.Combine(TestPaths.Schemas, "..", "samples", "legacy-orders"));

    [Fact]
    public void Loads_with_no_errors_and_no_warnings()
    {
        var loaded = ModelLoader.Load(Sample);
        Assert.Empty(loaded.Diagnostics);
        Assert.Equal(["infra/storage/sales.yaml"], loaded.Storage.Select(f => f.Path));
    }

    [Fact]
    public void Builds_ten_mapped_entities_as_design_D15_says()
    {
        var build = MetamodelBuilder.Build(Sample);
        Assert.Empty(build.Diagnostics);
        var model = build.Model!;
        Assert.All(model.Entities, e => Assert.True(e.IsMapped, e.QualifiedName));
        Assert.Equal(
            [
                ("Sales.Category", "categories", "category_id", SoftDeleteKind.None, DeleteMode.Disabled, false),
                ("Sales.Customer", "Customers", "CustomerID", SoftDeleteKind.None, DeleteMode.Disabled, false),
                ("Sales.Employee", "employees", "employee_id", SoftDeleteKind.None, DeleteMode.Disabled, true),
                ("Sales.Order", "Orders", "OrderID", SoftDeleteKind.Timestamp, DeleteMode.Soft, false),
                ("Sales.OrderDetail", "order_details", "order_id,product_id", SoftDeleteKind.Timestamp, DeleteMode.Soft, false),
                ("Sales.OrderItem", "order_items", "order_item_id", SoftDeleteKind.None, DeleteMode.Hard, false),
                ("Sales.Product", "products", "product_id", SoftDeleteKind.Flag, DeleteMode.Soft, false),
                ("Sales.ProductSales", "product_sales", "product_id", SoftDeleteKind.None, DeleteMode.Disabled, true),
                ("Sales.Shipper", "shippers", "shipper_id", SoftDeleteKind.None, DeleteMode.Hard, false),
                ("Sales.Territory", "territories", "TerritoryCode", SoftDeleteKind.None, DeleteMode.Hard, false),
            ],
            model.Entities.OrderBy(e => e.QualifiedName, StringComparer.Ordinal)
                .Select(e => (e.QualifiedName, e.Table, string.Join(",", e.Key.Parts.Select(p => p.Column)), e.SoftDelete.Kind, e.Storage.DeleteMode, e.ReadOnly)));

        var product = model.FindEntity("Sales.Product")!;
        Assert.Equal("is_deleted", product.SoftDelete.Column);
        Assert.Equal(16, product.Field("category")!.IntegerWidth);
        Assert.Equal(("categories", "category_id"), (product.Field("category")!.Target!.Table, product.Field("category")!.Target!.KeyColumn));

        // Composite key (add-composite-keys): OrderDetail is keyed by order then product, has no id field and is a child of Order.
        var detail = model.FindEntity("Sales.OrderDetail")!;
        Assert.Equal(["order", "product"], detail.Key.Parts.Select(p => p.Name));
        Assert.Equal([KeyType.Int, KeyType.Int], detail.Key.PartTypes);
        Assert.Equal(["order", "product", "quantity"], detail.Fields.Select(f => f.Name));
        Assert.True(detail.IsChild);
        Assert.Equal("order", detail.OwnerField!.Name);
        Assert.Equal(["details"], model.FindEntity("Sales.Order")!.Children.Select(c => c.Name));

        var order = model.FindEntity("Sales.Order")!;
        Assert.Equal(new SoftDeleteDef(SoftDeleteKind.Timestamp, "CancelledAt", "timestamp"), order.SoftDelete);
        Assert.Equal("timestamp", order.Field("orderDate")!.PhysicalType);
        Assert.Equal(("Customers", "CustomerID"), (order.Field("customer")!.Target!.Table, order.Field("customer")!.Target!.KeyColumn));
        Assert.Equal(16, model.FindEntity("Sales.Category")!.Id.IntegerWidth);

        // Uuid key with a database default, string key assigned by the caller, and a reference between them (design D15).
        var shipper = model.FindEntity("Sales.Shipper")!;
        Assert.Equal((KeyType.Uuid, false, KeyGeneration.Default), (shipper.Key.Type, shipper.Key.Assigned, shipper.Storage.KeyGeneration));
        var territory = model.FindEntity("Sales.Territory")!;
        Assert.Equal((KeyType.String, true, KeyGeneration.None, 20), (territory.Key.Type, territory.Key.Assigned, territory.Storage.KeyGeneration, (int)territory.Key.MaxLength!));
        Assert.Equal(("shippers", "shipper_id", KeyType.Uuid), (territory.Field("shipper")!.Target!.Table, territory.Field("shipper")!.Target!.KeyColumn, territory.Field("shipper")!.Target!.KeyType));
        Assert.Equal(["City", "Country"], model.FindEntity("Sales.Customer")!.Columns.Select(c => c.Column).Where(c => c is "City" or "Country"));
    }

    [Fact]
    public void Every_model_file_is_formatted()
    {
        var checkedFiles = 0;
        foreach (var file in Directory.GetFiles(Sample, "*.yaml", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var relative = Path.GetRelativePath(Sample, file).Replace('\\', '/');
            if (ModelFormatter.KindOf(relative) is not { } kind) continue;
            var text = File.ReadAllText(file).Replace("\r\n", "\n");
            Assert.True(text == ModelFormatter.Format(text, kind), $"{relative} is not formatted; run karu fmt");
            checkedFiles++;
        }
        Assert.Equal(6, checkedFiles);   // app.yaml, sales.app.yaml, sales.scenarios.yaml, datasources.yaml, identity.yaml, storage/sales.yaml
    }
}
