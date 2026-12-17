using Karu.Cli;

namespace Karu.Cli.Tests;

/// <summary>add-sqlserver-provider 9.2 (design D5): <c>karu migrations add</c> on a temp copy of <c>fixtures/customers</c>
/// declaring sqlite and sqlserver. SQL Server cannot alter a table yet, so a changed table is refused for the whole
/// run; a new table is still written to every dialect folder.</summary>
[Collection(CliCollection.Name)]
public sealed class SqlServerMigrationsAddTests : IDisposable
{
    const string Refusal = "sqlserver: changing an existing table ('customers_customer_address') is not supported yet; it comes in a later Karu release. No script was written.";

    readonly string _tmp = Path.Combine(Path.GetTempPath(), "karu-cli-mssql-" + Guid.NewGuid().ToString("N"));
    readonly string? _selection = Environment.GetEnvironmentVariable("KARU_DATASOURCE");
    string Model => Path.Combine(_tmp, "model");
    string Migrations => Path.Combine(Model, "migrations");
    string Snapshot => Path.Combine(Migrations, "model-snapshot.json");
    string Yaml => Path.Combine(Model, "features", "customers", "customers.app.yaml");

    public SqlServerMigrationsAddTests()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) dir = dir.Parent;
        CopyDir(Path.Combine(dir!.FullName, "tests", "Karu.Cli.Tests", "fixtures", "customers"), Model);
        File.WriteAllText(Path.Combine(Model, "infra", "datasources.yaml"),
            "default: { dialect: sqlite, file: data/app.db }\nsqlserver: { dialect: sqlserver, connectionEnv: KARU_SQLSERVER_CONNECTION }\n");
        Environment.SetEnvironmentVariable("KARU_DATASOURCE", null);
        Assert.Equal(0, Run("migrations", "add", Model).Code);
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

    string[] Files() => Directory.GetFiles(Migrations, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToArray();

    [Fact]
    public void Altered_table_is_refused_and_nothing_is_written_in_any_dialect_folder()
    {
        var files = Files();
        var snapshot = File.ReadAllText(Snapshot);
        Assert.Contains(Path.Combine(Migrations, "sqlserver", "0001_create_customer_and_customer_address.sql"), files);

        var text = File.ReadAllText(Yaml);
        const string last = "      preferred: { type: bool }\n";
        Assert.Contains(last, text);
        File.WriteAllText(Yaml, text.Replace(last, last + "      note:      { type: string, max: 40 }\n"));
        Assert.Equal(0, Run("validate", Model).Code);

        var r = Run("migrations", "add", Model);
        Assert.Equal(1, r.Code);
        Assert.Equal("", r.Out);
        Assert.Equal(Refusal, r.Err.Trim());
        Assert.Equal(files, Files());
        Assert.Equal(snapshot, File.ReadAllText(Snapshot));
    }

    [Fact]
    public void New_table_is_still_written_to_every_dialect_folder()
    {
        var before = Files();
        var text = File.ReadAllText(Yaml);
        File.WriteAllText(Yaml, text.Replace("stateMachines:",
            "  CustomerNote:\n    fields:\n      text: { type: string, required: true, max: 200 }\n\nstateMachines:"));
        Assert.Equal(0, Run("validate", Model).Code);

        var r = Run("migrations", "add", Model, "add_note");
        Assert.Equal(0, r.Code);
        Assert.Equal("", r.Err);
        var added = Files().Except(before).Select(f => Path.GetRelativePath(Migrations, f).Replace('\\', '/')).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(["sqlite/0002_add_note.sql", "sqlserver/0002_add_note.sql"], added);
        var script = File.ReadAllText(Path.Combine(Migrations, "sqlserver", "0002_add_note.sql"));
        Assert.Contains("CREATE TABLE \"customers_customer_note\"", script);
        Assert.Contains("nvarchar(200)", script);
    }
}
