using System.Data.Common;
using Karu.Data.Dialect;
using Karu.Data.Migrations;
using Karu.Data.Schema;
using Karu.Metamodel;
using static Karu.Data.SqlServer.Tests.TestSupport;

namespace Karu.Data.SqlServer.Tests;

/// <summary>sqlserver-dialect "Create-table DDL" (design D6): goldens without a server, then the scripts on a real one.</summary>
public class DdlTests
{
    private static FieldDef Bounded(string name, int max, bool unique = false, bool required = true) =>
        new(name, FieldType.String, Naming.Column(name), Label.ForField("catalogue", "Product", name),
            required: required, unique: unique, max: max);

    private static FieldDef Reference(string entity, string name, string target, bool required) =>
        new(name, FieldType.Ref, Naming.ReferenceColumn(name), Label.ForField("catalogue", entity, name),
            required: required, target: new ReferenceTarget("Catalogue." + target, Naming.Table("catalogue", target)));

    /// <summary>Product with a <c>brand</c> reference to Catalogue.Brand; every string is bounded, as the model rules require.</summary>
    internal static EntityDef ReferencingProduct() => new("catalogue", "Product",
    [
        Bounded("sku", 32, unique: true),
        Bounded("name", 200),
        Reference("Product", "brand", "Brand", required: true),
        Field("price", FieldType.Decimal, precision: 12, scale: 2),
    ]);

    internal static EntityDef Brand() => new("catalogue", "Brand", [Bounded("name", 100, unique: true)]);

    /// <summary>The self-reference of the sample: <c>parent</c> points at Catalogue.Category.</summary>
    internal static EntityDef Category() => new("catalogue", "Category",
        [Bounded("name", 100, unique: true), Reference("Category", "parent", "Category", required: false)]);

    internal static string Render(SqlServerProvider p, EntityDef entity) =>
        string.Join("\n\n", SchemaOperation.ForNewEntity(entity).Select(p.Ddl.Render)) + "\n";

    [Fact]
    public void Create_product_matches_golden_byte_for_byte_without_a_server()
    {
        var actual = Render(new SqlServerProvider(null), ReferencingProduct());
        AssertGolden("create_product.sqlserver.sql", actual);
        Assert.Contains("CREATE TABLE \"catalogue_product\" (", actual);
        Assert.Contains("\"id\" bigint IDENTITY(1,1) CONSTRAINT \"pk_catalogue_product\" PRIMARY KEY", actual);
        Assert.Contains("\"deleted_at\" datetimeoffset(3),", actual);
        Assert.Contains("\"sku\" nvarchar(32) COLLATE Latin1_General_100_BIN2 NOT NULL", actual);
        Assert.Contains("\"brand_id\" bigint NOT NULL CONSTRAINT \"fk_catalogue_product_brand_id\" REFERENCES \"catalogue_brand\" (\"id\")", actual);
        Assert.Contains("\"price\" decimal(12,2) NOT NULL", actual);
        Assert.Contains("CREATE UNIQUE INDEX \"ux_catalogue_product_sku\" ON \"catalogue_product\" (\"sku\") WHERE \"deleted_at\" IS NULL;", actual);
        Assert.Contains("CREATE INDEX \"ix_catalogue_product_brand_id\" ON \"catalogue_product\" (\"brand_id\");", actual);
    }

    [Fact]
    public void Create_brand_matches_golden_byte_for_byte_without_a_server()
    {
        var actual = Render(new SqlServerProvider(null), Brand());
        AssertGolden("create_brand.sqlserver.sql", actual);
        Assert.Contains("\"name\" nvarchar(100) COLLATE Latin1_General_100_BIN2 NOT NULL", actual);
    }

    [Fact]
    public void Create_category_with_a_self_reference_matches_golden_without_a_server()
    {
        var actual = Render(new SqlServerProvider(null), Category());
        AssertGolden("create_category.sqlserver.sql", actual);
        Assert.Contains("\"parent_id\" bigint CONSTRAINT \"fk_catalogue_category_parent_id\" REFERENCES \"catalogue_category\" (\"id\")", actual);
        Assert.DoesNotContain("ON DELETE", actual);
    }

    [Theory]
    [InlineData(FieldType.Int, "int")]
    [InlineData(FieldType.Bool, "bit")]
    [InlineData(FieldType.String, "nvarchar(max) COLLATE Latin1_General_100_BIN2")]
    [InlineData(FieldType.Date, "date")]
    [InlineData(FieldType.DateTime, "datetimeoffset(3)")]
    public void Column_types_per_field_type(FieldType type, string expected)
    {
        var types = new SqlServerTypeMapper();
        Assert.Equal(expected + " NOT NULL", types.ColumnType(Field("f", type)));
        Assert.Equal(expected, types.ColumnType(Field("f", type, required: false)));
    }

    [Fact]
    public void Enum_is_nvarchar_max_and_decimal_carries_precision_and_scale()
    {
        var types = new SqlServerTypeMapper();
        Assert.Equal("nvarchar(max) COLLATE Latin1_General_100_BIN2 NOT NULL", types.ColumnType(Field("c", FieldType.Enum, values: ["A", "B"])));
        Assert.Equal("decimal(28,4)", types.ColumnType(Field("p", FieldType.Decimal, required: false, precision: 28, scale: 4)));
    }

    [Fact]
    public void A_unique_string_or_enum_without_a_max_is_nvarchar_850_because_nvarchar_max_cannot_be_indexed()
    {
        var types = new SqlServerTypeMapper();
        const string bin2 = " COLLATE Latin1_General_100_BIN2 NOT NULL";
        Assert.Equal("nvarchar(850)" + bin2, types.ColumnType(Field("f", FieldType.String, unique: true)));
        Assert.Equal("nvarchar(850)" + bin2, types.ColumnType(Bounded("f", 0, unique: true)));
        Assert.Equal("nvarchar(850)" + bin2, types.ColumnType(Bounded("f", 4001, unique: true)));
        Assert.Equal("nvarchar(32)" + bin2, types.ColumnType(Bounded("f", 32, unique: true)));
        Assert.Equal("nvarchar(850)" + bin2, types.ColumnType(Field("f", FieldType.Enum, unique: true, values: ["A", "B"])));
        Assert.Equal("nvarchar(max)" + bin2, types.ColumnType(Field("f", FieldType.String)));
        Assert.Equal("nvarchar(max)" + bin2, types.ColumnType(Field("f", FieldType.Enum, values: ["A", "B"])));
    }

    [Theory]
    [InlineData(1, "nvarchar(1)")]
    [InlineData(4000, "nvarchar(4000)")]
    [InlineData(4001, "nvarchar(max)")]
    public void A_string_is_sized_by_its_max_up_to_4000_characters(int max, string expected) =>
        Assert.Equal(expected + " COLLATE Latin1_General_100_BIN2 NOT NULL", new SqlServerTypeMapper().ColumnType(Bounded("f", max)));

    [Fact]
    public void Platform_deletedAt_is_nullable_datetimeoffset_and_optional_reference_has_no_not_null()
    {
        var types = new SqlServerTypeMapper();
        Assert.Equal("datetimeoffset(3)", types.ColumnType(FieldDef.PlatformDeletedAt));
        var parent = new FieldDef("parent", FieldType.Ref, "parent_id", new Label("p", "Parent"),
            target: new ReferenceTarget("Catalogue.Category", "catalogue_category"));
        Assert.Equal("bigint REFERENCES \"catalogue_category\" (\"id\")", types.ColumnType(parent));
        Assert.Equal("bigint CONSTRAINT \"fk_t_parent_id\" REFERENCES \"catalogue_category\" (\"id\")", types.ColumnDefinition(parent, "t"));
    }

    [Fact]
    public void Default_id_is_an_identity_column()
    {
        var types = new SqlServerTypeMapper();
        Assert.Equal("bigint IDENTITY(1,1) PRIMARY KEY", types.ColumnType(FieldDef.PlatformId));
        Assert.Equal("bigint IDENTITY(1,1) CONSTRAINT \"pk_t\" PRIMARY KEY", types.ColumnDefinition(FieldDef.PlatformId, "t"));
    }

    [Fact]
    public void Provider_without_connection_string_renders_but_refuses_to_connect()
    {
        using var p = new SqlServerProvider(null);
        Assert.Equal("sqlserver", p.Name);
        Assert.Equal(new DialectLimits(MaxParameters: 2098, MaxDecimalPrecision: 28, MaxIndexKeyBytes: 1700, MaxPrimaryKeyBytes: 900), p.Limits);
        p.RegisterTypeHandlers();
        Assert.NotEmpty(p.Ddl.Render(SchemaOperation.ForNewEntity(Brand())[0]));
        var ex = Assert.Throws<InvalidOperationException>(() => p.Connections.Open());
        Assert.Equal("no connection string", ex.Message);
    }

    [Fact]
    public void An_invalid_connection_string_throws_ArgumentException_that_quotes_nothing()
    {
        const string cs = "Server=localhost;User Id=u;Password=hunter2;Bogus Keyword=secret";
        var ex = Assert.ThrowsAny<ArgumentException>(() => new SqlServerProvider(cs));
        Assert.DoesNotContain("secret", ex.ToString());
        Assert.DoesNotContain("hunter2", ex.ToString());
        Assert.ThrowsAny<ArgumentException>(() => new SqlServerConnectionFactory("not a connection string"));
        using var p = new SqlServerProvider("Server=localhost;User Id=u;Password=hunter2");
        Assert.DoesNotContain("hunter2", p.ToString());
        Assert.DoesNotContain("hunter2", p.Connections.ToString());
    }

    [Fact]
    public void Platform_names_follow_the_platform_schema()
    {
        using var plain = new SqlServerProvider(null);
        using var schemed = new SqlServerProvider(null, "karu");
        Assert.Null(plain.PlatformNames.Schema);
        Assert.Equal("karu", schemed.PlatformNames.Schema);
        Assert.Empty(SqlServerPlatformSchemaGuard.Check(null!, plain.PlatformNames)); // no schema, no command
    }

    [Fact]
    public void Compiler_is_the_SqlKata_compiler()
    {
        using var p = new SqlServerProvider(null);
        Assert.IsType<Karu.Data.SqlKata.SqlKataQueryCompiler>(p.QueryCompiler);
    }

    /// <summary>An altered table is rendered (add-sqlserver-migrations D2): the S2 refusal is gone, the text is the summary comment
    /// and a batch per statement.</summary>
    [Fact]
    public void Altering_a_table_renders_text_instead_of_refusing()
    {
        var before = new EntityDef("catalogue", "Product", [Field("sku", FieldType.String, unique: true), Field("name", FieldType.String)]);
        var after = new EntityDef("catalogue", "Product", [Field("sku", FieldType.String, unique: true), Field("name", FieldType.String), Field("note", FieldType.String, required: false)]);
        var old = ModelSnapshot.From([before]);
        var alter = Assert.IsType<AlterTable>(AlterDiff.Compare(old.Tables[0], after, old).Alter);
        using var p = new SqlServerProvider(null);
        var sql = p.Ddl.Render(alter);
        Assert.StartsWith("-- ", sql);
        Assert.Equal("ALTER TABLE \"catalogue_product\" ADD \"note\" nvarchar(max) COLLATE Latin1_General_100_BIN2 NULL;\nGO", sql[(sql.IndexOf('\n') + 1)..]);
    }

    [Theory]
    [InlineData(FieldType.Int, "int")]
    [InlineData(FieldType.Bool, "bit")]
    [InlineData(FieldType.String, "nvarchar(max) COLLATE Latin1_General_100_BIN2")]
    [InlineData(FieldType.Enum, "nvarchar(max) COLLATE Latin1_General_100_BIN2")]
    [InlineData(FieldType.Date, "date")]
    [InlineData(FieldType.DateTime, "datetimeoffset(3)")]
    [InlineData(FieldType.Decimal, "decimal(12,2)")]
    public void Storage_type_is_the_type_alone_for_every_field_type(FieldType type, string expected)
    {
        Assert.Equal(expected, SqlServerTypeMapper.StorageType(Field("f", type, values: type == FieldType.Enum ? ["A", "B"] : null)));
        Assert.Equal(expected, SqlServerTypeMapper.StorageType(Field("f", type, required: false, values: type == FieldType.Enum ? ["A", "B"] : null)));
    }

    [Fact]
    public void Storage_type_of_text_follows_max_and_unique_and_of_a_reference_the_target_key()
    {
        Assert.Equal("nvarchar(32) COLLATE Latin1_General_100_BIN2", SqlServerTypeMapper.StorageType(Bounded("f", 32)));
        Assert.Equal("nvarchar(850) COLLATE Latin1_General_100_BIN2", SqlServerTypeMapper.StorageType(Field("f", FieldType.String, unique: true)));
        Assert.Equal("nvarchar(max) COLLATE Latin1_General_100_BIN2", SqlServerTypeMapper.StorageType(Bounded("f", 4001)));

        FieldDef Ref(ReferenceTarget target) => new("r", FieldType.Ref, "r_id", new Label("r", "R"), required: true, target: target);
        Assert.Equal("bigint", SqlServerTypeMapper.StorageType(Reference("Product", "brand", "Brand", required: true)));
        Assert.Equal("uniqueidentifier", SqlServerTypeMapper.StorageType(Ref(new ReferenceTarget("C.T", "c_t", KeyType: KeyType.Uuid))));
        Assert.Equal("nvarchar(40) COLLATE Latin1_General_100_BIN2",
            SqlServerTypeMapper.StorageType(Ref(new ReferenceTarget("C.T", "c_t", KeyType: KeyType.String, KeyMaxLength: 40))));
        Assert.Equal("nvarchar(450) COLLATE Latin1_General_100_BIN2",
            SqlServerTypeMapper.StorageType(Ref(new ReferenceTarget("C.T", "c_t", KeyType: KeyType.String))));
        Assert.Equal("bigint", SqlServerTypeMapper.StorageType(FieldDef.PlatformId));
        Assert.Equal("datetimeoffset(3)", SqlServerTypeMapper.StorageType(FieldDef.PlatformDeletedAt));
        Assert.Throws<NotSupportedException>(() => SqlServerTypeMapper.StorageType(
            FieldDef.ForValue("billing", new Label("b", "B"), new ValueObjectDef("customers", "Address", [Bounded("line1", 20)]), true)));
    }

    [Fact]
    public void Foreign_key_target_is_the_text_after_REFERENCES()
    {
        Assert.Equal("\"catalogue_brand\" (\"id\")", SqlServerTypeMapper.ForeignKeyTarget(new ReferenceTarget("Catalogue.Brand", "catalogue_brand")));
        Assert.Equal("\"sales\".\"brands\" (\"brand_id\")",
            SqlServerTypeMapper.ForeignKeyTarget(new ReferenceTarget("Sales.Brand", "brands", "sales", "brand_id", Mapped: true)));
    }

    [Fact]
    public void A_mapped_entity_cannot_be_created_until_a_later_release()
    {
        var storage = new EntityStorage(StorageMode.Mapped, null, KeyGeneration.Identity, null, SoftDeleteDef.None, DeleteMode.Hard, false, [], null);
        var mapped = new EntityDef("sales", "Category",
            [new FieldDef("name", FieldType.String, "name", new Label("name", "name"), required: true, mapped: true)],
            storage: storage, table: "categories", id: FieldDef.ForMappedId("category_id", "smallint"));
        using var p = new SqlServerProvider(null);
        Assert.Throws<NotSupportedException>(() => p.Ddl.Render(new CreateTable(mapped)));
    }

    /// <summary>A managed composite-keyed entity (OrderLine, key: [order, product]): the generated CREATE TABLE carries a
    /// composite named primary key so duplicate keys are rejected by the database.</summary>
    internal static EntityDef ManagedOrderLine()
    {
        var order = new FieldDef("order", FieldType.Ref, Naming.ReferenceColumn("order"), Label.ForField("sales", "OrderLine", "order"),
            required: true, target: new ReferenceTarget("Catalogue.Brand", "catalogue_brand"));
        var product = Field("product", FieldType.Int);
        var quantity = Field("quantity", FieldType.Int);
        return new("sales", "OrderLine", [order, product, quantity], key: KeyDef.Composite([order, product]));
    }

    [Fact]
    public void Composite_key_create_table_has_a_named_primary_key_on_both_columns_without_a_server()
    {
        var actual = Render(new SqlServerProvider(null), ManagedOrderLine());
        AssertGolden("create_order_line.sqlserver.sql", actual);
        Assert.Contains("CONSTRAINT \"pk_sales_order_line\" PRIMARY KEY (\"order_id\", \"product\")", actual);
    }

    [DbFact]
    public void The_scripts_run_and_create_named_constraints_filtered_indexes_and_bin2_text()
    {
        using var db = new TestDb();
        using var c = db.Open();
        Exec(c, Render(db.Provider, Brand()));
        Exec(c, Render(db.Provider, Category()));
        Exec(c, Render(db.Provider, ReferencingProduct()));

        Assert.Equal("Latin1_General_100_BIN2", Scalar(c, "SELECT collation_name FROM sys.columns WHERE object_id = OBJECT_ID('catalogue_product') AND name = 'sku'"));
        Assert.Equal(1, Scalar(c, "SELECT COUNT(*) FROM sys.key_constraints WHERE name = 'pk_catalogue_product' AND type = 'PK'"));
        Assert.Equal(1, Scalar(c, "SELECT COUNT(*) FROM sys.foreign_keys WHERE name = 'fk_catalogue_product_brand_id'"));
        Assert.Equal(1, Scalar(c, "SELECT COUNT(*) FROM sys.foreign_keys WHERE name = 'fk_catalogue_category_parent_id' AND parent_object_id = referenced_object_id"));
        Assert.Equal(1, Scalar(c, "SELECT COUNT(*) FROM sys.indexes WHERE name = 'ux_catalogue_product_sku' AND is_unique = 1 AND has_filter = 1 AND filter_definition = '([deleted_at] IS NULL)'"));
        Assert.Equal(1, Scalar(c, "SELECT COUNT(*) FROM sys.indexes WHERE name = 'ix_catalogue_product_brand_id' AND is_unique = 0"));
        Assert.Equal(true, Scalar(c, "SELECT is_identity FROM sys.columns WHERE object_id = OBJECT_ID('catalogue_product') AND name = 'id'"));
    }

    [DbFact]
    public void A_unique_value_is_free_again_once_its_row_is_soft_deleted_and_comparison_is_exact()
    {
        using var db = new TestDb();
        using var c = db.Open();
        Exec(c, Render(db.Provider, Brand()));
        Exec(c, "INSERT INTO catalogue_brand (name) VALUES (N'Acme')");
        Assert.ThrowsAny<DbException>(() => Exec(c, "INSERT INTO catalogue_brand (name) VALUES (N'Acme')"));
        Exec(c, "INSERT INTO catalogue_brand (name) VALUES (N'acme')"); // BIN2: case counts
        Exec(c, "UPDATE catalogue_brand SET deleted_at = SYSDATETIMEOFFSET() WHERE name = N'Acme'");
        Exec(c, "INSERT INTO catalogue_brand (name) VALUES (N'Acme')");
        Assert.Equal(3, Scalar(c, "SELECT COUNT(*) FROM catalogue_brand"));
    }

    [DbFact]
    public void Composite_key_primary_key_is_enforced_on_a_real_database()
    {
        using var db = new TestDb();
        using var c = db.Open();
        Exec(c, Render(db.Provider, Brand()));
        Exec(c, "INSERT INTO catalogue_brand (name) VALUES (N'Acme')");
        Exec(c, Render(db.Provider, ManagedOrderLine()));
        const string insert = "INSERT INTO sales_order_line (order_id, product, quantity) VALUES (1, 1, 1)";
        Exec(c, insert);
        Assert.ThrowsAny<DbException>(() => Exec(c, insert));
        Assert.ThrowsAny<DbException>(() => Exec(c, "INSERT INTO sales_order_line (order_id, product, quantity) VALUES (99, 1, 1)"));
    }
}
