namespace Karu.Metamodel.Tests;

public class ReferenceAndQueryTests
{
    static FieldDef Field(string name, FieldType type) =>
        new(name, type, Naming.Column(name), Label.ForField("catalogue", "X", name));

    static FieldDef Ref(string name, string target, string table) =>
        new(name, FieldType.Ref, Naming.ReferenceColumn(name), Label.ForField("catalogue", "X", name),
            target: new ReferenceTarget(target, table));

    [Theory]
    [InlineData("brand", "brand_id")]
    [InlineData("parentCategory", "parent_category_id")]
    public void Reference_column_is_snake_case_plus_id(string field, string column) =>
        Assert.Equal(column, Naming.ReferenceColumn(field));

    [Fact]
    public void Reference_field_carries_its_target()
    {
        var brand = Ref("brand", "Catalogue.Brand", "catalogue_brand");
        Assert.Equal(FieldType.Ref, brand.Type);
        Assert.Equal("brand_id", brand.Column);
        Assert.Equal(new ReferenceTarget("Catalogue.Brand", "catalogue_brand"), brand.Target);
        Assert.Null(Field("name", FieldType.String).Target);
    }

    [Fact]
    public void Target_is_required_for_references_only()
    {
        Assert.Throws<ArgumentException>(() => new FieldDef("brand", FieldType.Ref, "brand_id", new Label("k", "Brand")));
        Assert.Throws<ArgumentException>(() => new FieldDef("name", FieldType.String, "name", new Label("k", "Name"),
            target: new ReferenceTarget("Catalogue.Brand", "catalogue_brand")));
        Assert.Throws<ArgumentException>(() => new FieldDef("brand", FieldType.Ref, "brand_id", new Label("k", "Brand"),
            target: new ReferenceTarget("Catalogue.Brand", "bad table")));
    }

    [Fact]
    public void Self_reference_needs_no_object_cycle()
    {
        var category = new EntityDef("catalogue", "Category",
            [Field("name", FieldType.String), Ref("parent", "Catalogue.Category", "catalogue_category")]);
        Assert.Equal(category.QualifiedName, category.Field("parent")!.Target!.QualifiedName);
        Assert.Equal(category.Table, category.Field("parent")!.Target!.Table);
    }

    [Fact]
    public void Display_field_is_name_when_declared()
    {
        var e = new EntityDef("catalogue", "Product",
            [Field("sku", FieldType.String), Field("name", FieldType.String), Field("price", FieldType.Decimal)]);
        Assert.Equal("name", e.DisplayField.Name);
    }

    [Fact]
    public void Display_field_is_the_first_string_field_without_name()
    {
        var e = new EntityDef("sales", "Voucher", [Field("amount", FieldType.Decimal), Field("code", FieldType.String), Field("note", FieldType.String)]);
        Assert.Equal("code", e.DisplayField.Name);
    }

    [Fact]
    public void Display_field_is_id_without_string_fields()
    {
        var e = new EntityDef("booking", "Slot", [Field("number", FieldType.Int)]);
        Assert.Same(e.Id, e.DisplayField);
    }

    [Fact]
    public void A_name_field_that_is_not_text_is_not_the_display_field()
    {
        var e = new EntityDef("booking", "Slot", [Field("name", FieldType.Int), Field("label", FieldType.String)]);
        Assert.Equal("label", e.DisplayField.Name);
    }

    [Fact]
    public void Query_is_constructed_and_found_by_feature_and_name()
    {
        var product = new EntityDef("catalogue", "Product", [Field("name", FieldType.String), Field("price", FieldType.Decimal),
            Ref("brand", "Catalogue.Brand", "catalogue_brand")]);
        ConditionDef where = new CondAll([
            new CondCompare("status", CondOp.In, new List<object> { "Draft", "Active" }),
            new CondAny([new CondCompare("price", CondOp.Ge, 10m), new CondNot(new CondCompare("brand", CondOp.IsNull, null))]),
            new CondCompare("brand.name", CondOp.StartsWith, "Lum"),
        ]);
        var query = new QueryDef("ActiveProducts", "catalogue", "Catalogue.Product", ["name", "brand.name"], where,
            [new OrderDef("price", Descending: true), new OrderDef("name")]);
        var feature = new FeatureDef("catalogue", "Catalogue", [product], [query]);
        var app = new AppModel("a", "A", [feature], new DataSourceDef("default", "sqlite", "a.db"));

        Assert.Same(query, app.FindQuery("catalogue", "ActiveProducts"));
        Assert.Null(app.FindQuery("catalogue", "Missing"));
        Assert.Null(app.FindQuery("other", "ActiveProducts"));
        Assert.Equal("Catalogue.ActiveProducts", query.QualifiedName);
        Assert.Equal([query], app.Queries);
        Assert.False(query.OrderBy[1].Descending);
        Assert.Equal(10, Enum.GetValues<CondOp>().Length);
    }

    [Fact]
    public void Feature_without_queries_has_an_empty_list()
    {
        var feature = new FeatureDef("catalogue", "Catalogue", []);
        Assert.Empty(feature.Queries);
    }
}
