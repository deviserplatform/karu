using Karu.Cli;

namespace Karu.Cli.Tests;

/// <summary>add-extension-sdk 5.2 (computed-fields \"Storage of computed fields\"): <c>karu migrations add</c> on a temp
/// copy of the sample put back to its committed 0001 state (no premium, rule, contracts, extensions, customers feature, 0002, 0003 or 0004 scripts,
/// and none of the price changes of add-handlers-and-events), both dialects. The copy adds the contract and the field; <c>migrations add</c> loads no extensions (D11), so the copy
/// needs no extension project.</summary>
[Collection(CliCollection.Name)]
public sealed class ComputedMigrationTests : IDisposable
{
    const string StatusLine = "      status:         { type: enum, required: true, values: [Draft, Active, Discontinued], default: Draft }\n";
    const string Contract = "\ncontracts:\n  IsPremium: { kind: calculation, input: Product, output: bool }\n";

    readonly string _tmp = Path.Combine(Path.GetTempPath(), "karu-cli-computed-" + Guid.NewGuid().ToString("N"));
    readonly string? _selection = Environment.GetEnvironmentVariable("KARU_DATASOURCE");
    string Model => Path.Combine(_tmp, "model");
    string Migrations => Path.Combine(Model, "migrations");
    string Snapshot => Path.Combine(Migrations, "model-snapshot.json");
    string Catalogue => Path.Combine(Model, "features", "catalogue", "catalogue.app.yaml");

    /// <summary>Copies the sample with its committed migrations (both dialects), without <c>data/</c>, and rewinds the
    /// copy to the state of script 0001 (before group 10 of add-extension-sdk added premium).</summary>
    public ComputedMigrationTests()
    {
        CopyDir(PilotPath(), Model);
        if (Directory.Exists(Path.Combine(Model, "data"))) Directory.Delete(Path.Combine(Model, "data"), true);
        SampleCustomers.Remove(Model); // the copy is the sample as of 0003: no customers feature, no 0004 scripts
        RewindTo0001();
        Environment.SetEnvironmentVariable("KARU_DATASOURCE", null);
    }

    const string SamplePremium = "      premium:        { type: bool, computed: IsPremium, stored: true }\n    rules: [PremiumNeedsWarranty]\n";
    const string SampleContracts = "contracts:\n  IsPremium:            { kind: calculation, input: Product, output: bool }\n" +
        "  PremiumNeedsWarranty: { kind: rule, input: Product }\n\n";
    const string SnapshotPremium = " },\n        { \"name\": \"premium\", \"fieldType\": \"bool\", \"required\": false, \"unique\": false, " +
        "\"precision\": 0, \"scale\": 0, \"references\": null }";

    /// <summary>What add-handlers-and-events D10 added to the sample catalogue (script 0003).</summary>
    static readonly string[] SamplePriceChanges =
    [
        "\n  PriceChange:\n    fields:\n      product: { ref: Product, required: true }\n" +
        "      price:   { type: decimal, required: true, min: 0, precision: 12, scale: 2 }\n" +
        "      percent: { type: decimal, required: true, min: -50, max: 100, precision: 5, scale: 2 }\n",
        "  ApplyPriceChange:     { kind: commandHandler, input: Product }\n" +
        "  RecordPriceChange:    { kind: eventHandler, event: ProductRepriced }\n",
        "  RepriceProduct:\n    on: Product\n    availableWhen: { status: Active }\n" +
        "    input: { percent: { type: decimal, required: true, min: -50, max: 100, precision: 5, scale: 2 } }\n" +
        "    handler: ApplyPriceChange\n    emits: ProductRepriced\n\n" +
        "events:\n  ProductRepriced: { fields: { sku: string, price: decimal, percent: decimal } }\n\n" +
        "subscribers:\n  - { on: ProductRepriced, handler: RecordPriceChange }\n",
        "  PriceChange:        { read: [Manager] }\n  RepriceProduct:     [Manager]\n",
    ];

    /// <summary>The catalogue without the price changes, premium, its rule and contracts; no extensions folder; the 0002
    /// and 0003 scripts removed and PriceChange and premium taken out of the snapshot: the copy is the sample as of its
    /// first migration.</summary>
    void RewindTo0001()
    {
        File.WriteAllText(Catalogue, SampleApprovals.Remove(File.ReadAllText(Catalogue)));
        SampleApprovals.RemoveJobs(Model); // infra/jobs.yaml names RefreshPremium, absent from the rewound catalogue (KARU710).
        foreach (var text in SamplePriceChanges) Edit(Catalogue, text, "");
        SampleRowFilter.Remove(Catalogue); // add-conditions-audit-row-filter: no row filter at script 0001
        foreach (var f in Directory.GetFiles(Migrations, "0003_*.sql", SearchOption.AllDirectories)) File.Delete(f);
        var snapshot = File.ReadAllText(Snapshot);
        var from = snapshot.IndexOf(",\n    {\n      \"entity\": \"Catalogue.PriceChange\"", StringComparison.Ordinal);
        var to = snapshot.LastIndexOf("\n  ]", StringComparison.Ordinal);
        Assert.True(from > 0 && to > from, "the snapshot ends with Catalogue.PriceChange");
        File.WriteAllText(Snapshot, snapshot[..from] + snapshot[to..]);
        Edit(Catalogue, SamplePremium, "");
        Edit(Catalogue, SampleContracts, "");
        Directory.Delete(Path.Combine(Model, "extensions"), true);
        foreach (var f in Directory.GetFiles(Migrations, "0002_*.sql", SearchOption.AllDirectories)) File.Delete(f);
        Edit(Snapshot, SnapshotPremium, " }");
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("KARU_DATASOURCE", _selection);
        try { Directory.Delete(_tmp, true); } catch (IOException) { }
    }

    static string PilotPath()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "samples", "backoffice");
    }

    static void CopyDir(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.GetDirectories(from))
            if (Path.GetFileName(d) is not ("bin" or "obj")) CopyDir(d, Path.Combine(to, Path.GetFileName(d)));
    }

    static (int Code, string Out, string Err) Run(params string[] args)
    {
        var o = new StringWriter(); var e = new StringWriter();
        var code = Program.Run(args, o, e);
        return (code, o.ToString(), e.ToString());
    }

    void Edit(string file, string from, string to)
    {
        var text = File.ReadAllText(file);
        Assert.Contains(from, text);
        File.WriteAllText(file, text.Replace(from, to));
    }

    void AddField(string premium, bool contract)
    {
        Edit(Catalogue, StatusLine, StatusLine + "      premium:        " + premium + "\n");
        if (contract) File.AppendAllText(Catalogue, Contract);
    }

    string[] Files() => Directory.GetFiles(Migrations, "*", SearchOption.AllDirectories)
        .Select(f => Path.GetRelativePath(Migrations, f).Replace('\\', '/')).Order(StringComparer.Ordinal).ToArray();

    string Script(string dialect) =>
        File.ReadAllText(Assert.Single(Directory.GetFiles(Path.Combine(Migrations, dialect), "0002_*.sql")));

    [Fact]
    public void Adding_a_stored_field_to_an_existing_entity_adds_the_nullable_column_on_both_dialects()
    {
        var before = File.ReadAllText(Snapshot);
        var first = File.ReadAllBytes(Path.Combine(Migrations, "sqlite", "0001_create_catalogue.sql"));
        AddField("{ type: bool, computed: IsPremium, stored: true }", contract: true);

        var r = Run("migrations", "add", Model);
        Assert.Equal("", r.Err);
        Assert.Equal(0, r.Code);
        Assert.DoesNotContain("review", r.Out);
        Assert.Equal(
            ["model-snapshot.json", "postgresql/0001_create_catalogue.sql", "postgresql/0002_alter_product.sql",
             "sqlite/0001_create_catalogue.sql", "sqlite/0002_alter_product.sql",
             "sqlserver/0001_create_catalogue.sql", "sqlserver/0002_alter_product.sql"],
            Files());
        Assert.Equal(first, File.ReadAllBytes(Path.Combine(Migrations, "sqlite", "0001_create_catalogue.sql")));

        var pg = Script("postgresql");
        Assert.Contains("-- Catalogue.Product: add premium\nALTER TABLE \"catalogue_product\" ADD COLUMN \"premium\" boolean;", pg);
        Assert.DoesNotContain("karu_review(", pg);
        Assert.DoesNotContain("UPDATE", pg);

        // The same change as the sample's committed 0002_add_premium scripts (only the file name differs).
        foreach (var dialect in new[] { "sqlite", "postgresql", "sqlserver" })
            Assert.Equal(File.ReadAllText(Path.Combine(PilotPath(), "migrations", dialect, "0002_add_premium.sql")), Script(dialect));

        var sqlite = Script("sqlite");
        Assert.Contains("-- Catalogue.Product: add premium\n", sqlite);
        Assert.Contains("\"premium\" INTEGER\n", sqlite); // nullable column in the rebuilt table, filled with NULL
        Assert.Contains("\"warranty_months\", \"status\", NULL FROM \"catalogue_product\";", sqlite);
        Assert.DoesNotContain("karu_review(", sqlite);

        var after = File.ReadAllText(Snapshot);
        Assert.NotEqual(before, after);
        Assert.Contains("\"name\": \"premium\"", after);
        Assert.DoesNotContain("computed", after);
        var premium = after[after.IndexOf("\"name\": \"premium\"", StringComparison.Ordinal)..];
        premium = premium[..premium.IndexOf('}')];
        Assert.Contains("\"fieldType\": \"bool\"", premium);
        Assert.Contains("\"required\": false", premium);
    }

    [Fact]
    public void Field_that_is_not_stored_writes_no_script()
    {
        var before = File.ReadAllText(Snapshot);
        Edit(Catalogue, StatusLine, StatusLine + "      label:          { type: string, computed: ProductLabel }\n");
        File.AppendAllText(Catalogue, "\ncontracts:\n  ProductLabel: { kind: calculation, input: Product, output: string }\n");
        var r = Run("migrations", "add", Model);
        Assert.Equal(("", 0), (r.Err, r.Code));
        Assert.Equal("no schema changes", r.Out.Trim());
        Assert.Equal(before, File.ReadAllText(Snapshot));
        Assert.DoesNotContain(Files(), f => f.Contains("0002_", StringComparison.Ordinal));
    }

    [Fact]
    public void Making_an_optional_bool_field_computed_and_stored_writes_no_script()
    {
        AddField("{ type: bool }", contract: false);
        var r = Run("migrations", "add", Model, "add_premium");
        Assert.Equal(("", 0), (r.Err, r.Code));
        var snapshot = File.ReadAllText(Snapshot);
        var files = Files();
        Assert.Contains("sqlite/0002_add_premium.sql", files);

        Edit(Catalogue, "premium:        { type: bool }", "premium:        { type: bool, computed: IsPremium, stored: true }");
        File.AppendAllText(Catalogue, Contract);
        r = Run("migrations", "add", Model);
        Assert.Equal(("", 0), (r.Err, r.Code));
        Assert.Equal("no schema changes", r.Out.Trim());
        Assert.Equal(snapshot, File.ReadAllText(Snapshot));
        Assert.Equal(files, Files());
    }
}
