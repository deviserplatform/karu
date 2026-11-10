using Karu.Extensions.Sdk;
using Karu.Metamodel;
using SdkKind = Karu.Extensions.Sdk.ContractKind;

namespace Karu.Extensions.Tests;

public sealed class SchemaMapTests
{
    static AppModel Good => Fixture.Build(Fixture.Good).Model;

    [Fact]
    public void EntityMapsEveryFieldButDeletedAt()
    {
        var product = SchemaMap.Entity(Good.FindEntity("Catalogue.Product")!);
        Assert.Equal("Catalogue.Product", product.QualifiedName);
        Assert.Equal(
        [
            ("id", FieldKind.Id, false),
            ("sku", FieldKind.String, false),
            ("name", FieldKind.String, false),
            ("brand", FieldKind.Ref, false),
            ("price", FieldKind.Decimal, false),
            ("warrantyMonths", FieldKind.Int, false),
            ("status", FieldKind.Enum, false),
            ("premium", FieldKind.Bool, true),
        ], product.Fields.Select(f => (f.Name, f.Kind, f.IsComputed)));
        Assert.False(product.HasField("deletedAt"));
        Assert.Equal("id", product.IdField!.Name);
    }

    [Theory]
    [InlineData(FieldType.Id, FieldKind.Id)]
    [InlineData(FieldType.String, FieldKind.String)]
    [InlineData(FieldType.Int, FieldKind.Int)]
    [InlineData(FieldType.Decimal, FieldKind.Decimal)]
    [InlineData(FieldType.Bool, FieldKind.Bool)]
    [InlineData(FieldType.Date, FieldKind.Date)]
    [InlineData(FieldType.DateTime, FieldKind.DateTime)]
    [InlineData(FieldType.Enum, FieldKind.Enum)]
    [InlineData(FieldType.Ref, FieldKind.Ref)]
    [InlineData(FieldType.Value, FieldKind.Value)]
    public void FieldKindsMapOneToOne(FieldType type, FieldKind kind) => Assert.Equal(kind, SchemaMap.Kind(type));

    [Fact]
    public void EveryFieldTypeHasAKind()
    {
        var types = Enum.GetValues<FieldType>();
        Assert.Equal(types.Select(t => t.ToString()), types.Select(t => SchemaMap.Kind(t).ToString()));
    }

    [Fact]
    public void ContractOutputMapping()
    {
        var model = Good;
        var calc = SchemaMap.Contract(model.FindContract("Catalogue.IsPremium")!, model);
        Assert.Equal(("Catalogue.IsPremium", SdkKind.Calculation, (FieldKind?)FieldKind.Bool), (calc.QualifiedName, calc.Kind, calc.Output));
        Assert.Equal("Catalogue.Product", calc.Input.QualifiedName);
        Assert.True(calc.Input.Find("premium")!.IsComputed);

        var rule = SchemaMap.Contract(model.FindContract("Catalogue.PremiumNeedsWarranty")!, model);
        Assert.Equal((SdkKind.Rule, (FieldKind?)null), (rule.Kind, rule.Output));
    }

    [Fact]
    public void CodeBuiltContractOutputs()
    {
        var entity = new EntityDef("orders", "Order", [new FieldDef("placedOn", FieldType.Date, "placed_on", Label.ForField("orders", "Order", "placedOn"))]);
        var model = new AppModel("m", "M", [new FeatureDef("orders", "Orders", [entity], [])
        {
            Contracts =
            [
                new ContractDef("Due", "orders", Karu.Metamodel.ContractKind.Calculation, "Orders.Order", FieldType.DateTime, []),
                new ContractDef("Total", "orders", Karu.Metamodel.ContractKind.Calculation, "Orders.Order", FieldType.Decimal, []),
            ],
        }], new DataSourceDef("default", "sqlite", "data/app.db", null));
        Assert.Equal([FieldKind.DateTime, FieldKind.Decimal], model.Contracts.Select(c => SchemaMap.Contract(c, model).Output!.Value));
        Assert.Equal(["id", "placedOn"], SchemaMap.Entity(entity).Fields.Select(f => f.Name));
    }
}
