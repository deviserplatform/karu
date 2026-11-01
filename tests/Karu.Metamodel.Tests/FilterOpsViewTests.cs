namespace Karu.Metamodel.Tests;

/// <summary>add-views design D4: <see cref="FilterOps.For(FieldType, bool)"/> and the view operators
/// <see cref="FilterOps.ForView"/>, derived from the user-filter table (in after ne where eq is offered, bool without in,
/// a reference only isNull when optional).</summary>
public class FilterOpsViewTests
{
    static string[] Ops(string list) => list.Length == 0 ? [] : list.Split(',');

    [Theory]
    [InlineData(FieldType.String, "contains,startsWith,eq,ne,in")]
    [InlineData(FieldType.Enum, "eq,ne,in")]
    [InlineData(FieldType.Int, "eq,ne,in,lt,le,gt,ge")]
    [InlineData(FieldType.Decimal, "eq,ne,in,lt,le,gt,ge")]
    [InlineData(FieldType.Date, "eq,ne,in,lt,le,gt,ge")]
    [InlineData(FieldType.DateTime, "eq,ne,in,lt,le,gt,ge")]
    [InlineData(FieldType.Bool, "eq")]
    [InlineData(FieldType.Ref, "")]
    [InlineData(FieldType.Id, "")]
    public void Required_field_view_ops_by_type(FieldType type, string expected) =>
        Assert.Equal(Ops(expected), FilterOps.ForView(type, required: true));

    [Theory]
    [InlineData(FieldType.String, "contains,startsWith,eq,ne,in,isNull")]
    [InlineData(FieldType.Enum, "eq,ne,in,isNull")]
    [InlineData(FieldType.Int, "eq,ne,in,lt,le,gt,ge,isNull")]
    [InlineData(FieldType.Decimal, "eq,ne,in,lt,le,gt,ge,isNull")]
    [InlineData(FieldType.Date, "eq,ne,in,lt,le,gt,ge,isNull")]
    [InlineData(FieldType.DateTime, "eq,ne,in,lt,le,gt,ge,isNull")]
    [InlineData(FieldType.Bool, "eq,isNull")]
    [InlineData(FieldType.Ref, "isNull")]
    [InlineData(FieldType.Id, "")]
    public void Optional_field_view_ops_by_type(FieldType type, string expected) =>
        Assert.Equal(Ops(expected), FilterOps.ForView(type, required: false));

    [Theory]
    [InlineData(FieldType.String, "contains,startsWith,eq,ne")]
    [InlineData(FieldType.Enum, "eq,ne")]
    [InlineData(FieldType.Int, "eq,ne,lt,le,gt,ge")]
    [InlineData(FieldType.Decimal, "eq,ne,lt,le,gt,ge")]
    [InlineData(FieldType.Date, "eq,ne,lt,le,gt,ge")]
    [InlineData(FieldType.DateTime, "eq,ne,lt,le,gt,ge")]
    [InlineData(FieldType.Bool, "eq")]
    [InlineData(FieldType.Ref, "eq")]
    [InlineData(FieldType.Id, "")]
    public void User_filter_ops_by_type_and_required(FieldType type, string expected)
    {
        Assert.Equal(Ops(expected), FilterOps.For(type, required: true));
        var optional = expected.Length == 0 ? [] : Ops(expected + ",isNull");
        Assert.Equal(optional, FilterOps.For(type, required: false));
    }

    [Theory]
    [InlineData(FieldType.String)]
    [InlineData(FieldType.Enum)]
    [InlineData(FieldType.Int)]
    [InlineData(FieldType.Decimal)]
    [InlineData(FieldType.Date)]
    [InlineData(FieldType.DateTime)]
    [InlineData(FieldType.Bool)]
    [InlineData(FieldType.Ref)]
    public void For_field_def_calls_the_type_overload(FieldType type)
    {
        foreach (var required in new[] { true, false })
        {
            var field = new FieldDef("f", type, "f", Label.ForField("catalogue", "Product", "f"), required: required,
                enumValues: type == FieldType.Enum ? ["A", "B"] : null,
                target: type == FieldType.Ref ? new ReferenceTarget("Catalogue.Brand", "catalogue_brand") : null);
            Assert.Equal(FilterOps.For(type, required), FilterOps.For(field));
        }
        Assert.Empty(FilterOps.For(FieldDef.PlatformId));
    }

    [Fact]
    public void View_ops_extend_user_filter_ops_with_in_only()
    {
        foreach (var type in Enum.GetValues<FieldType>().Where(t => t != FieldType.Ref))
            foreach (var required in new[] { true, false })
                Assert.Equal(FilterOps.For(type, required), FilterOps.ForView(type, required).Where(o => o != FilterOps.In));
        Assert.Equal("in", FilterOps.In);
        Assert.False(FilterOps.TryParse(FilterOps.In, out _));   // user filters never offer in
    }
}
