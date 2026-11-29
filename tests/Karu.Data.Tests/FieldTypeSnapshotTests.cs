using Karu.Data.Migrations;
using Karu.Model;

namespace Karu.Data.Tests;

/// <summary>add-field-types design D5: short and typed fields expand to the long form, so switching a model between
/// the forms changes nothing in the migration snapshot and needs no migration.</summary>
public sealed class FieldTypeSnapshotTests
{
    const string Short = """
        types:
          Money: { type: decimal, precision: 12, scale: 2, min: 0 }
          Status: { type: enum, values: [Open, Closed], default: Open }
        valueObjects:
          Address:
            fields:
              city: string
              zip: string?
        entities:
          Customer:
            fields:
              name: { type: string, max: 100, required: true, unique: true }
              shipping: Address
          Order:
            fields:
              customer: Customer
              status: Status
              total: Money
              discount: Money?
              placedAt: datetime
              replaces: Order?
        """;

    const string Long = """
        valueObjects:
          Address:
            fields:
              city: { type: string, required: true }
              zip: { type: string }
        entities:
          Customer:
            fields:
              name: { type: string, max: 100, required: true, unique: true }
              shipping: { value: Address, required: true }
          Order:
            fields:
              customer: { ref: Customer, required: true }
              status: { type: enum, values: [Open, Closed], default: Open, required: true }
              total: { type: decimal, precision: 12, scale: 2, min: 0, required: true }
              discount: { type: decimal, precision: 12, scale: 2, min: 0 }
              placedAt: { type: datetime, required: true }
              replaces: { ref: Order }
        """;

    static string Snapshot(string application)
    {
        var root = Path.Combine(Path.GetTempPath(), "karu-field-type-snapshot-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "features/shop"));
        Directory.CreateDirectory(Path.Combine(root, "infra"));
        try
        {
            File.WriteAllText(Path.Combine(root, "app.yaml"), "schemaVersion: 1\nname: shop\nfeatures: [shop]\n");
            File.WriteAllText(Path.Combine(root, "infra/datasources.yaml"), "default: { dialect: sqlite, file: data/shop.db }\n");
            File.WriteAllText(Path.Combine(root, "features/shop/shop.app.yaml"), application);
            var result = MetamodelBuilder.Build(root);
            Assert.True(result.Model != null, string.Join("\n", result.Diagnostics));
            return ModelSnapshot.From(result.Model!.Entities).ToJson();
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Short_and_typed_fields_give_the_long_form_snapshot() => Assert.Equal(Snapshot(Long), Snapshot(Short));
}
