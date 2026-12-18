using Karu.Data.Migrations;

namespace Karu.Data.SqlServer.Tests.Migrations;

/// <summary>A temp migrations folder plus a <see cref="TestDb"/> (its own login and schema) for the alter tests of group 3.
/// Dispose drops the schema and deletes the folder. Only create it inside a <see cref="SqlServerFactAttribute"/> test.</summary>
internal sealed class SqlServerAlterWorkspace : IDisposable
{
    public TestDb Db { get; } = new();

    public string Root { get; } = Path.Combine(Path.GetTempPath(), $"karu-ssalt-{Guid.NewGuid():N}");

    public string Dir => Path.Combine(Root, "migrations", SqlServerProvider.DialectName);

    public string SnapshotPath => Path.Combine(Root, "migrations", ModelSnapshot.FileName);

    public SqlServerProvider Provider => Db.Provider;

    public SqlServerAlterWorkspace() => Directory.CreateDirectory(Dir);

    public string AddScript(string name, string sql)
    {
        var p = Path.Combine(Dir, name);
        File.WriteAllText(p, sql, new System.Text.UTF8Encoding(false));
        return p;
    }

    public void Dispose()
    {
        Db.Dispose();
        try { Directory.Delete(Root, true); } catch (IOException) { }
    }
}
