namespace Karu.Metamodel.Tests;

/// <summary>ui-metadata "User filters in list metadata": ops by type, isNull only when not required (design D5).</summary>
public class FilterOpsTests
{
    private static FieldDef F(FieldType type, bool required = true) =>
        new("f", type, "f", Label.ForField("catalogue", "Product", "f"), required: required,
            enumValues: type == FieldType.Enum ? ["A", "B"] : null,
            target: type == FieldType.Ref ? new ReferenceTarget("Catalogue.Brand", "catalogue_brand") : null);

    [Theory]
    [InlineData(FieldType.String, "contains,startsWith,eq,ne")]
    [InlineData(FieldType.Enum, "eq,ne")]
    [InlineData(FieldType.Int, "eq,ne,lt,le,gt,ge")]
    [InlineData(FieldType.Decimal, "eq,ne,lt,le,gt,ge")]
    [InlineData(FieldType.Date, "eq,ne,lt,le,gt,ge")]
    [InlineData(FieldType.DateTime, "eq,ne,lt,le,gt,ge")]
    [InlineData(FieldType.Bool, "eq")]
    [InlineData(FieldType.Ref, "eq")]
    public void Required_field_ops_by_type(FieldType type, string expected) =>
        Assert.Equal(expected.Split(','), FilterOps.For(F(type)));

    [Theory]
    [InlineData(FieldType.String, "contains,startsWith,eq,ne,isNull")]
    [InlineData(FieldType.Enum, "eq,ne,isNull")]
    [InlineData(FieldType.Int, "eq,ne,lt,le,gt,ge,isNull")]
    [InlineData(FieldType.Decimal, "eq,ne,lt,le,gt,ge,isNull")]
    [InlineData(FieldType.Date, "eq,ne,lt,le,gt,ge,isNull")]
    [InlineData(FieldType.DateTime, "eq,ne,lt,le,gt,ge,isNull")]
    [InlineData(FieldType.Bool, "eq,isNull")]
    [InlineData(FieldType.Ref, "eq,isNull")]
    public void Optional_field_adds_isNull_last(FieldType type, string expected) =>
        Assert.Equal(expected.Split(','), FilterOps.For(F(type, required: false)));

    [Fact]
    public void Platform_id_offers_no_ops() => Assert.Empty(FilterOps.For(FieldDef.PlatformId));

    [Fact]
    public void Every_offered_op_parses_to_its_operator_and_names_are_case_sensitive()
    {
        Assert.True(FilterOps.TryParse("startsWith", out var op));
        Assert.Equal(CondOp.StartsWith, op);
        Assert.True(FilterOps.TryParse("isNull", out op));
        Assert.Equal(CondOp.IsNull, op);
        foreach (var name in FilterOps.For(F(FieldType.String, required: false)).Concat(FilterOps.For(F(FieldType.Int))))
            Assert.True(FilterOps.TryParse(name, out _), name);
        Assert.False(FilterOps.TryParse("EQ", out _));
        Assert.False(FilterOps.TryParse("in", out _));
    }
}
