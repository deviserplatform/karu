using Karu.Cli;

namespace Karu.Cli.Tests;

/// <summary>add-children-and-value-objects group 3: <c>karu migrations add</c> on a temp copy of
/// <c>fixtures/customers</c> (design D12's Customer, CustomerAddress and Address): the first script, a collection added
/// to an existing root, and the refused child changes (exit 1, nothing written, snapshot unchanged).</summary>
[Collection(CliCollection.Name)]
public sealed class AggregateMigrationsTests : IDisposable
{
    const string ChildrenBlock = "    children:\n      addresses: { entity: CustomerAddress, readonlyWhen: { status: Blocked } }\n";
    const string AggregateLine = "    aggregate: true\n";
    const string AddressEntity =
        "  CustomerAddress:\n    fields:\n      label:     { type: string, required: true, max: 40 }\n" +
        "      address:   { value: Address, required: true }\n      preferred: { type: bool }\n\n";

    readonly string _tmp = Path.Combine(Path.GetTempPath(), "karu-cli-agg-" + Guid.NewGuid().ToString("N"));
    readonly string? _selection = Environment.GetEnvironmentVariable("KARU_DATASOURCE");
    string Model => Path.Combine(_tmp, "model");
    string Migrations => Path.Combine(Model, "migrations");
    string Sql => Path.Combine(Migrations, "sqlite");
    string Snapshot => Path.Combine(Migrations, "model-snapshot.json");
    string Yaml => Path.Combine(Model, "features", "customers", "customers.app.yaml");
    string _original = "";

    public AggregateMigrationsTests()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) dir = dir.Parent;
        CopyDir(Path.Combine(dir!.FullName, "tests", "Karu.Cli.Tests", "fixtures", "customers"), Model);
        Environment.SetEnvironmentVariable("KARU_DATASOURCE", null);
        _original = File.ReadAllText(Yaml);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("KARU_DATASOURCE", _selection);
        try { Directory.Delete(_tmp, true); } catch (IOException) { }
    }

    static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.GetDirectories(from)) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }

    static (int Code, string Out, string Err) Run(params string[] args)
    {
        var o = new StringWriter(); var e = new StringWriter();
        var code = Program.Run(args, o, e);
        return (code, o.ToString(), e.ToString());
    }

    string[] Files() => Directory.Exists(Migrations)
        ? Directory.GetFiles(Migrations, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToArray() : [];

    /// <summary>The model without the Customer children and CustomerAddress as a plain entity.</summary>
    void WritePlainModel() => File.WriteAllText(Yaml, _original.Replace(ChildrenBlock, "").Replace(AggregateLine, ""));

    /// <summary>The model with Customer only: no CustomerAddress and no children.</summary>
    void WriteRootOnlyModel() => File.WriteAllText(Yaml, _original.Replace(ChildrenBlock, "").Replace(AddressEntity, ""));

    void WriteFullModel() => File.WriteAllText(Yaml, _original);

    [Fact]
    public void First_migration_creates_the_root_then_the_child_and_marks_only_the_owner_column()
    {
        var r = Run("migrations", "add", Model);
        Assert.Equal(0, r.Code);
        Assert.Equal("", r.Err);
        var script = File.ReadAllText(Path.Combine(Sql, "0001_create_customer_and_customer_address.sql"));
        Assert.True(script.IndexOf("CREATE TABLE \"customers_customer\"", StringComparison.Ordinal)
            < script.IndexOf("CREATE TABLE \"customers_customer_address\"", StringComparison.Ordinal));
        Assert.Contains("\"billing_line1\" TEXT NOT NULL", script);
        Assert.Contains("\"billing_postal_code\" TEXT NOT NULL", script);
        Assert.Contains("\"address_postal_code\" TEXT NOT NULL", script);
        Assert.Contains("\"customer_id\" INTEGER NOT NULL REFERENCES \"customers_customer\" (\"id\")", script);
        Assert.Contains("CREATE INDEX \"ix_customers_customer_address_customer_id\"", script);
        var snapshot = File.ReadAllText(Snapshot);
        Assert.Contains("\"name\": \"billing.postalCode\"", snapshot);
        Assert.Contains("\"name\": \"address.line1\"", snapshot);
        Assert.Single(snapshot.Split("\"owner\": true")[1..]);
        Assert.Equal(0, Run("migrations", "add", Model).Code); // nothing changes the second time
        Assert.Equal(2, Files().Length);
    }

    [Fact]
    public void Collection_added_to_an_existing_root_writes_only_the_child_table()
    {
        WriteRootOnlyModel();
        Assert.Equal(0, Run("migrations", "add", Model, "create_customer").Code);
        var snapshotBefore = File.ReadAllText(Snapshot);
        WriteFullModel();
        var r = Run("migrations", "add", Model, "add_addresses");
        Assert.Equal(0, r.Code);
        var script = File.ReadAllText(Path.Combine(Sql, "0002_add_addresses.sql"));
        Assert.StartsWith("-- Generated by karu migrations add from model diff: create Customers.CustomerAddress\n", script);
        Assert.Contains("CREATE TABLE \"customers_customer_address\"", script);
        Assert.DoesNotContain("customers_customer\" (\n", script.Replace("customers_customer_address", ""));
        Assert.NotEqual(snapshotBefore, File.ReadAllText(Snapshot));
    }

    [Fact]
    public void Existing_entity_becomes_a_child_is_refused_and_nothing_is_written()
    {
        WritePlainModel();
        Assert.Equal(0, Run("migrations", "add", Model, "create_customers").Code);
        var (files, snapshot) = (Files(), File.ReadAllText(Snapshot));
        WriteFullModel();
        var r = Run("migrations", "add", Model, "add_addresses");
        Assert.Equal(1, r.Code);
        Assert.Contains("Customers.CustomerAddress: an existing entity cannot become a child unless it has a required reference 'customer' to its root", r.Err);
        Assert.Equal(files, Files());
        Assert.Equal(snapshot, File.ReadAllText(Snapshot));
    }

    [Fact]
    public void Child_leaving_its_collection_is_refused_and_nothing_is_written()
    {
        Assert.Equal(0, Run("migrations", "add", Model, "create_customers").Code);
        var (files, snapshot) = (Files(), File.ReadAllText(Snapshot));
        WritePlainModel();
        var r = Run("migrations", "add", Model, "detach_addresses");
        Assert.Equal(1, r.Code);
        Assert.Contains("Customers.CustomerAddress: a child entity cannot leave or change its collection", r.Err);
        Assert.Equal(files, Files());
        Assert.Equal(snapshot, File.ReadAllText(Snapshot));
    }

    [Fact]
    public void Supported_change_beside_a_refused_child_change_writes_no_script()
    {
        WritePlainModel();
        Assert.Equal(0, Run("migrations", "add", Model, "create_customers").Code);
        var (files, snapshot) = (Files(), File.ReadAllText(Snapshot));
        File.WriteAllText(Yaml, _original.Replace("      blockReason: { type: string, max: 200 }\n",
            "      blockReason: { type: string, max: 200 }\n      ean:         { type: string, max: 13 }\n"));
        var r = Run("migrations", "add", Model, "both");
        Assert.Equal(1, r.Code);
        Assert.Contains("Customers.CustomerAddress: an existing entity cannot become a child unless it has a required reference 'customer' to its root", r.Err);
        Assert.Equal(files, Files());
        Assert.Equal(snapshot, File.ReadAllText(Snapshot));
        Assert.DoesNotContain(Directory.GetFiles(Sql), f => File.ReadAllText(f).Contains("ean"));
    }
}
