namespace Karu.Metamodel.Tests;

/// <summary>The sql query and query parameter types (add-sql-queries design D3).</summary>
public class SqlQueryMetamodelTypeTests
{
    static FieldDef Column(string name, FieldType type, int scale = FieldDef.DefaultScale) =>
        new(name, type, Naming.Column(name), new Label($"catalogue.queries.BrandSummary.columns.{name}", Naming.LabelText(name)), scale: scale);

    static readonly IReadOnlyDictionary<string, SqlFileDef> Files =
        new Dictionary<string, SqlFileDef> { ["sqlite"] = new("features/catalogue/BrandSummary.sqlite.sql", "select 1") };

    static SqlQueryDef Query(
        IReadOnlyList<SqlColumnDef>? columns = null, IReadOnlyList<string>? reads = null, int maxRows = SqlQueryDef.DefaultMaxRows,
        IReadOnlyDictionary<string, SqlFileDef>? files = null, IReadOnlyList<QueryParamDef>? @params = null, IReadOnlyList<string>? roles = null) =>
        new("BrandSummary", "catalogue", "BrandSummary", @params ?? [], columns ?? [new("brand", Column("brand", FieldType.String))],
            reads ?? ["Catalogue.Product"], false, maxRows, roles ?? ["Manager"], files ?? Files);

    [Fact]
    public void Constants_have_the_documented_values()
    {
        Assert.Equal((1000, 10000, 2), (SqlQueryDef.DefaultMaxRows, SqlQueryDef.MaxMaxRows, SqlQueryDef.DefaultScale));
    }

    [Fact]
    public void Constructor_keeps_what_it_is_given_and_names_and_labels_follow_the_name()
    {
        var q = Query(maxRows: 50);
        Assert.Equal(("BrandSummary", "catalogue", "BrandSummary", 50, false), (q.Name, q.Feature, q.File, q.MaxRows, q.Unfiltered));
        Assert.Equal("Catalogue.BrandSummary", q.QualifiedName);
        Assert.Equal(new Label("catalogue.queries.BrandSummary", "Brand summary"), q.Label);
        Assert.Equal(["Catalogue.Product"], q.Reads);
        Assert.Equal(["Manager"], q.Roles);
        Assert.Equal("select 1", q.Files["sqlite"].Text);
        Assert.Empty(q.Params);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(10000)]
    public void Row_caps_at_the_limits_are_accepted(int maxRows) => Assert.Equal(maxRows, Query(maxRows: maxRows).MaxRows);

    [Theory]
    [InlineData(0)]
    [InlineData(10001)]
    [InlineData(-1)]
    public void Row_cap_out_of_range_is_refused(int maxRows)
    {
        var e = Assert.Throws<ArgumentException>(() => Query(maxRows: maxRows));
        Assert.Contains("maxRows must be 1 to 10000", e.Message);
        Assert.Equal("MaxRows", e.ParamName);
    }

    [Fact]
    public void No_columns_no_reads_and_no_files_are_refused()
    {
        Assert.Equal("Columns", Assert.Throws<ArgumentException>(() => Query(columns: [])).ParamName);
        Assert.Equal("Reads", Assert.Throws<ArgumentException>(() => Query(reads: [])).ParamName);
        Assert.Equal("Files", Assert.Throws<ArgumentException>(() => Query(files: new Dictionary<string, SqlFileDef>())).ParamName);
    }

    [Theory]
    [InlineData(FieldType.Enum)]
    [InlineData(FieldType.Id)]
    public void A_column_of_type_enum_or_id_is_refused(FieldType type)
    {
        var field = type == FieldType.Enum
            ? new FieldDef("status", FieldType.Enum, "status", Label.ForField("catalogue", "Product", "status"), enumValues: ["Draft"])
            : new FieldDef("id", FieldType.Id, "id", Label.ForField("catalogue", "Product", "id"));
        var e = Assert.Throws<ArgumentException>(() => Query(columns: [new("c", field)]));
        Assert.Contains($"column 'c' cannot be of type {type}", e.Message);
    }

    [Fact]
    public void A_column_of_type_ref_or_value_is_refused()
    {
        var reference = new FieldDef("brand", FieldType.Ref, "brand_id", Label.ForField("catalogue", "Product", "brand"),
            target: new ReferenceTarget("Catalogue.Brand", "catalogue_brand"));
        Assert.Throws<ArgumentException>(() => Query(columns: [new("brand", reference)]));
        var address = new ValueObjectDef("customers", "Address", [Column("city", FieldType.String)]);
        Assert.Throws<ArgumentException>(() => Query(columns: [new("billing", FieldDef.ForValue("billing", Label.ForField("c", "C", "billing"), address))]));
    }

    [Fact]
    public void Every_scalar_column_type_is_accepted_and_the_scale_defaults_to_two()
    {
        FieldType[] types = [FieldType.String, FieldType.Int, FieldType.Decimal, FieldType.Bool, FieldType.Date, FieldType.DateTime];
        var q = Query(columns: types.Select(t => new SqlColumnDef(t.ToString().ToLowerInvariant(), Column("c", t))).ToArray());
        Assert.Equal(6, q.Columns.Count);
        Assert.Equal(SqlQueryDef.DefaultScale, q.Columns[2].Field.Scale);
        Assert.Equal(4, Query(columns: [new("p", Column("p", FieldType.Decimal, scale: 4))]).Columns[0].Field.Scale);
    }

    [Fact]
    public void Params_are_found_by_name_and_labelled()
    {
        var label = new Label("catalogue.queries.BrandSummary.params.minPrice", Naming.LabelText("minPrice"));
        var q = Query(@params: [new("minPrice", new FieldDef("minPrice", FieldType.Decimal, "min_price", label), true)]);
        Assert.Equal("Min price", q.FindParam("minPrice")!.Field.Label.Text);
        Assert.True(q.FindParam("minPrice")!.Required);
        Assert.Null(q.FindParam("maxPrice"));
    }

    [Fact]
    public void Query_def_built_with_the_old_constructor_has_no_params()
    {
        var q = new QueryDef("AllProducts", "catalogue", "Catalogue.Product", ["name"], null, []);
        Assert.Empty(q.Params);
        Assert.Null(q.FindParam("minPrice"));
        var param = new QueryParamDef("minPrice", new FieldDef("minPrice", FieldType.Decimal, "min_price", new Label("k", "Min price")), false);
        var withParams = q with { Params = [param] };
        Assert.Same(param, withParams.FindParam("minPrice"));
    }

    [Fact]
    public void A_param_ref_names_a_parameter_and_compares_by_value()
    {
        var c = new CondCompare("price", CondOp.Ge, new ParamRef("minPrice"));
        Assert.Equal(new ParamRef("minPrice"), c.Value);
        Assert.Equal("minPrice", ((ParamRef)c.Value!).Name);
    }

    [Fact]
    public void Features_and_models_list_and_find_sql_queries()
    {
        var q = Query();
        var feature = new FeatureDef("catalogue", "Catalogue", []) { SqlQueries = [q] };
        var other = new FeatureDef("customers", "Customers", []);
        var model = new AppModel("shop", "Shop", [feature, other], new DataSourceDef("default", "sqlite", "data/app.db", null));
        Assert.Same(q, Assert.Single(model.SqlQueries));
        Assert.Same(q, model.FindSqlQuery("catalogue", "BrandSummary"));
        Assert.Null(model.FindSqlQuery("catalogue", "Nothing"));
        Assert.Null(model.FindSqlQuery("customers", "BrandSummary"));
        Assert.Null(model.FindQuery("catalogue", "BrandSummary"));
        Assert.Empty(other.SqlQueries);
    }
}
