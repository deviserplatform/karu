using Karu.Data.Dialect;
using Karu.Data.Migrations;

namespace Karu.Tests;

/// <summary>
/// A <see cref="TestDb"/> plus a temp model folder with <c>migrations/&lt;dialect&gt;</c>. Dispose drops the database and
/// deletes the folder. Create it only inside <c>[DbFact]</c>/<c>[DbTheory]</c> tests.
/// </summary>
public sealed class MigrationWorkspace : IDisposable
{
    private readonly TestDb _db = new();

    public string Root { get; } = Path.Combine(Path.GetTempPath(), $"karu-mig-{Guid.NewGuid():N}");

    public string ScriptsDir => Path.Combine(Root, "migrations", Dialect.Name);

    public string SnapshotPath => Path.Combine(Root, "migrations", ModelSnapshot.FileName);

    public IDialectProvider Provider => _db.Provider;

    public MigrationWorkspace() => Directory.CreateDirectory(ScriptsDir);

    public string AddScript(string name, string sql)
    {
        var p = Path.Combine(ScriptsDir, name);
        File.WriteAllText(p, sql, new System.Text.UTF8Encoding(false));
        return p;
    }

    /// <summary>Writes the generated 0001_create_product.sql and the snapshot, like `karu migrations add`.</summary>
    public void AddProductMigration()
    {
        var snapshot = ModelSnapshot.From([TestSupport.Product()]);
        var plan = ScriptWriter.Plan(Provider, ScriptsDir, ModelSnapshot.Empty, snapshot);
        ScriptWriter.Write(ScriptsDir, plan.Script!);
        ScriptWriter.WriteSnapshot(SnapshotPath, snapshot);
    }

    public void Dispose()
    {
        _db.Dispose();
        try { Directory.Delete(Root, true); } catch (IOException) { }
    }
}
