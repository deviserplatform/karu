using System.Data.Common;
using Karu.Data.Sqlite;
using Karu.Metamodel;

namespace Karu.Data.Sqlite.Tests;

internal static class TestSupport
{
    public static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Karu.slnx not found above " + AppContext.BaseDirectory);
    }

    public static string GoldenDir => Path.Combine(RepoRoot(), "tests", "Karu.Data.Sqlite.Tests", "golden");

    public static FieldDef Field(string name, FieldType type, bool required = true, bool unique = false,
        int precision = 12, int scale = 2, IReadOnlyList<string>? values = null) =>
        new(name, type, Naming.Column(name), Label.ForField("catalogue", "Product", name),
            required: required, unique: unique, enumValues: values, precision: precision, scale: scale);

    public static EntityDef Product() => new("catalogue", "Product",
    [
        Field("sku", FieldType.String, unique: true),
        Field("name", FieldType.String),
        Field("brand", FieldType.String),
        Field("category", FieldType.Enum, values: ["Phones", "Laptops", "Tablets", "Televisions", "Audio", "Accessories"]),
        Field("price", FieldType.Decimal, precision: 12, scale: 2),
        Field("warrantyMonths", FieldType.Int),
    ]);

    private static FieldDef CField(string entity, string name, FieldType type, bool required = false, bool unique = false,
        IReadOnlyList<string>? values = null) =>
        new(name, type, Naming.Column(name), Label.ForField("catalogue", entity, name),
            required: required, unique: unique, enumValues: values, precision: 12, scale: 2);

    private static FieldDef CRef(string entity, string name, string target, bool required = false) =>
        new(name, FieldType.Ref, Naming.ReferenceColumn(name), Label.ForField("catalogue", entity, name), required: required,
            target: new ReferenceTarget("Catalogue." + target, Naming.Table("catalogue", target)));

    /// <summary>The catalogue with references (Brand, Category with parent, Product) and named queries.</summary>
    public static AppModel Catalogue()
    {
        var brand = new EntityDef("catalogue", "Brand", [CField("Brand", "name", FieldType.String, required: true, unique: true)]);
        var category = new EntityDef("catalogue", "Category",
            [CField("Category", "name", FieldType.String, required: true, unique: true), CRef("Category", "parent", "Category")]);
        var product = new EntityDef("catalogue", "Product",
        [
            CField("Product", "sku", FieldType.String, required: true, unique: true),
            CField("Product", "name", FieldType.String, required: true),
            CRef("Product", "brand", "Brand", required: true),
            CRef("Product", "category", "Category"),
            CField("Product", "price", FieldType.Decimal),
            CField("Product", "status", FieldType.Enum, values: ["Draft", "Active", "Discontinued"]),
        ]);
        string[] select = ["sku", "name", "brand.name", "category.name", "price", "status"];
        QueryDef[] queries =
        [
            new("AllProducts", "catalogue", "Catalogue.Product", select, null, [new OrderDef("name")]),
            new("ActiveProducts", "catalogue", "Catalogue.Product", select,
                new CondCompare("status", CondOp.Eq, "Active"), [new OrderDef("name")]),
            new("ProductTree", "catalogue", "Catalogue.Product", ["name", "brand.name", "category.parent.name"], null, []),
            new("LumProducts", "catalogue", "Catalogue.Product", ["name", "brand.name"],
                new CondCompare("brand.name", CondOp.StartsWith, "lum"), [new OrderDef("name")]),
            new("HundredPercent", "catalogue", "Catalogue.Product", ["name", "brand.name"],
                new CondCompare("brand.name", CondOp.StartsWith, "100%"), [new OrderDef("name")]),
            new("Expensive", "catalogue", "Catalogue.Product", ["name", "price", "brand"],
                new CondAll([new CondCompare("price", CondOp.Ge, 100m), new CondNot(new CondCompare("category", CondOp.IsNull, null))]),
                [new OrderDef("price", Descending: true)]),
            new("JoinGolden", "catalogue", "Catalogue.Product", ["name", "brand.name", "category.parent.name", "price"],
                new CondAll([new CondCompare("brand.name", CondOp.StartsWith, "Lum"), new CondCompare("price", CondOp.Ge, 100m)]),
                [new OrderDef("price", Descending: true), new OrderDef("brand.name")]),
        ];
        return new AppModel("backoffice", "Back office",
            [new FeatureDef("catalogue", "Catalogue", [brand, category, product], queries)],
            new DataSourceDef("default", "sqlite", null));
    }

    public sealed class TempDb : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"karu-{Guid.NewGuid():N}.db");
        public SqliteProvider Provider { get; }
        public TempDb() => Provider = new SqliteProvider(Path);
        public DbConnection Open() => Provider.Connections.Open();
        public void Dispose()
        {
            foreach (var f in new[] { Path, Path + "-wal", Path + "-shm", Path + "-journal" })
                if (File.Exists(f)) File.Delete(f);
        }
    }

    public static void Exec(DbConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    public static object? Scalar(DbConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }
}
