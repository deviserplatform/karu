using Karu.Data.Sqlite;

namespace Karu.Cli.Tests;

/// <summary>Mapped entities and migrations through <see cref="Program.Run"/> (add-storage-mapping 11.1, 11.2; schema-migrations
/// "Mapped entities left out", "Managed note references a mapped order", "Managed brand turned mapped", "Check refuses
/// too", "Legacy sample starts without migrations").</summary>
[Collection(CliCollection.Name)]
public sealed class MappedMigrationsTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "karu-cli-mappedmig-" + Guid.NewGuid().ToString("N"));
    private readonly string? _selection = Environment.GetEnvironmentVariable("KARU_DATASOURCE");

    public MappedMigrationsTests()
    {
        Directory.CreateDirectory(_tmp);
        Environment.SetEnvironmentVariable("KARU_DATASOURCE", null);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("KARU_DATASOURCE", _selection);
        try { Directory.Delete(_tmp, true); } catch (IOException) { }
    }

    private static (int Code, string Out, string Err) Run(params string[] args)
    {
        var o = new StringWriter(); var e = new StringWriter();
        var code = Program.Run(args, o, e);
        return (code, o.ToString(), e.ToString());
    }

    private static void Write(string root, string relative, string text)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private const string DataSources = "default: { dialect: sqlite, file: data/shop.db }\npostgres: { dialect: postgresql, connectionEnv: KARU_POSTGRES_CONNECTION }\n";

    /// <summary>A managed <c>Catalogue.Brand</c>, a mapped <c>Sales.Order</c> (table <c>Orders</c>, key <c>OrderID</c>) and
    /// a managed <c>Support.Ticket</c> that references the order.</summary>
    private string MixedModel()
    {
        var root = Path.Combine(_tmp, "mixed");
        Write(root, "app.yaml", "schemaVersion: 1\nname: mixed\nlabel: Mixed\nfeatures: [catalogue, sales, support]\n");
        Write(root, "infra/datasources.yaml", DataSources);
        Write(root, "features/catalogue/catalogue.app.yaml", "entities:\n  Brand:\n    fields:\n      name: { type: string, required: true, max: 100 }\n");
        Write(root, "features/sales/sales.app.yaml", "entities:\n  Order:\n    fields:\n      shipCity: { type: string, max: 30 }\n");
        Write(root, "infra/storage/sales.yaml", "dialect: postgresql\nentities:\n  Order:\n    mode: mapped\n    table: Orders\n    id: { column: OrderID, generate: identity }\n    columns:\n      shipCity: ShipCity\n");
        Write(root, "features/support/support.app.yaml", "entities:\n  Ticket:\n    fields:\n      subject: { type: string, required: true, max: 100 }\n      order: { ref: Sales.Order, required: true }\n");
        return root;
    }

    private static string Read(string root, string path) =>
        File.ReadAllText(Path.IsPathRooted(path) ? path : Path.Combine(root, path)).Replace("\r\n", "\n");

    [Fact]
    public void Mapped_entities_are_left_out_and_a_managed_reference_points_at_the_mapped_table()
    {
        var root = MixedModel();
        var r = Run("migrations", "add", root);
        Assert.True(r.Code == 0, r.Out + r.Err);

        var snapshot = Read(root, "migrations/model-snapshot.json");
        Assert.Contains("\"entity\": \"Catalogue.Brand\"", snapshot);
        Assert.Contains("\"entity\": \"Support.Ticket\"", snapshot);
        Assert.DoesNotContain("Sales.Order", snapshot);
        Assert.Contains("\"references\": \"Orders\"", snapshot);

        foreach (var dialect in new[] { "sqlite", "postgresql" })
        {
            var script = Read(root, Directory.GetFiles(Path.Combine(root, "migrations", dialect), "0001_*.sql").Single());
            Assert.Contains("catalogue_brand", script);
            Assert.Contains("support_ticket", script);
            Assert.DoesNotContain("CREATE TABLE \"Orders\"", script);
            Assert.DoesNotContain("CREATE TABLE Orders", script);
        }
        var pg = Read(root, Directory.GetFiles(Path.Combine(root, "migrations", "postgresql"), "0001_*.sql").Single());
        Assert.Contains("\"order_id\"", pg);
        Assert.Contains("REFERENCES \"Orders\" (\"OrderID\")", pg);
        Assert.Contains("CREATE TABLE \"catalogue_brand\"", pg);
        Assert.True(pg.IndexOf("catalogue_brand", StringComparison.Ordinal) >= 0);

        // The model has a mapped entity and a postgresql data source without platformSchema: KARU726 (a warning) goes to stderr.
        var check = Run("migrations", "check", root);
        Assert.Equal((0, "migrations match the model\n"), (check.Code, check.Out));
        Assert.StartsWith("infra/datasources.yaml:", check.Err);
        Assert.Contains("warning KARU726:", check.Err);
        var again = Run("migrations", "add", root);
        Assert.Equal((0, "no schema changes\n"), (again.Code, again.Out));
        Assert.Contains("warning KARU726:", again.Err);
    }

    private static List<string> Files(string root) =>
        [.. Directory.GetFiles(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
            .Select(p => $"{Path.GetRelativePath(root, p)} {Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(p)))}")];

    /// <summary>Managed brand with its snapshot, then a storage entry that maps it to its own table.</summary>
    private string BrandTurnedMapped()
    {
        var root = MixedModel();
        Assert.Equal(0, Run("migrations", "add", root).Code);
        Write(root, "infra/storage/catalogue.yaml", "dialect: postgresql\nentities:\n  Brand:\n    mode: mapped\n    table: catalogue_brand\n    id: { column: id, generate: identity }\n    columns:\n      name: name\n");
        return root;
    }

    [Fact]
    public void Managed_brand_turned_mapped_is_refused_by_add_and_nothing_changes()
    {
        var root = BrandTurnedMapped();
        var before = Files(Path.Combine(root, "migrations"));
        var r = Run("migrations", "add", root);
        Assert.Equal(1, r.Code);
        Assert.Contains("Catalogue.Brand is in migrations/model-snapshot.json and cannot become mapped; a table Karu created stays managed", r.Err);
        Assert.Equal("", r.Out);
        Assert.Equal(before, Files(Path.Combine(root, "migrations")));
    }

    [Fact]
    public void Check_refuses_a_managed_brand_turned_mapped_too()
    {
        var root = BrandTurnedMapped();
        var before = Files(Path.Combine(root, "migrations"));
        var r = Run("migrations", "check", root);
        Assert.Equal(1, r.Code);
        Assert.Contains("Catalogue.Brand", r.Err);
        Assert.Contains("cannot become mapped", r.Err);
        Assert.Equal(before, Files(Path.Combine(root, "migrations")));
    }

    private string LegacyCopy()
    {
        var root = Path.Combine(_tmp, "legacy-orders");
        CopyDir(DbVerifyCommandTests.SamplePath(), root);
        if (Directory.Exists(Path.Combine(root, "data"))) Directory.Delete(Path.Combine(root, "data"), true);
        return root;
    }

    private static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }

    [Fact]
    public void Legacy_sample_migrates_and_checks_without_a_migrations_folder()
    {
        var root = LegacyCopy();
        Directory.CreateDirectory(Path.Combine(root, "data"));
        var file = Path.Combine(root, "data", "legacy-orders.db");
        var provider = new SqliteProvider(file);
        using (var c = provider.Connections.Open())
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = File.ReadAllText(Path.Combine(root, "fixtures", "sqlite.sql"));
            cmd.ExecuteNonQuery();
        }

        var migrate = Run("migrate", root);
        Assert.Equal((0, "database is up to date\n", ""), (migrate.Code, migrate.Out.Replace("\r\n", "\n"), migrate.Err));
        Assert.False(Directory.Exists(Path.Combine(root, "migrations")));

        // Nothing is recorded for the model: the journal table is not created.
        using (var c = provider.Connections.Open())
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT count(*) FROM sqlite_schema WHERE name LIKE '%migration%'";
            Assert.Equal(0L, Convert.ToInt64(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture));
        }

        Assert.Equal(0, Run("migrations", "check", root).Code);
        var add = Run("migrations", "add", root);
        Assert.Equal((0, "no schema changes\n"), (add.Code, add.Out.Replace("\r\n", "\n")));
        Assert.False(Directory.Exists(Path.Combine(root, "migrations")));
    }
}
