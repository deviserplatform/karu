using Dapper;
using Karu.DataAccess;
using Microsoft.Data.Sqlite;
using Xunit.Abstractions;

namespace Karu.DataAccess.Tests;

/// <summary>Fresh in-memory SQLite database per test, with the hand-written schema and seed.</summary>
public static class Db
{
    public static string Dir => AppContext.BaseDirectory;

    public static SqliteConnection Open()
    {
        var conn = new SqliteConnection("Data Source=:memory:");
        conn.Open();
        conn.Execute("PRAGMA foreign_keys = ON;");
        conn.Execute(File.ReadAllText(Path.Combine(Dir, "sql", "schema.sqlite.sql")));
        conn.Execute(File.ReadAllText(Path.Combine(Dir, "sql", "seed.sqlite.sql")));
        return conn;
    }

    public static readonly Metamodel Model = PilotModel.Build();

    public static YamlQueryLoader.Loaded Queries { get; } =
        YamlQueryLoader.Load(File.ReadAllText(Path.Combine(Dir, "model", "orders.queries.yaml")), Dir);

    public static QueryDefinition Q(string name) => Queries.Queries[name];

    public static RequestContext User(string name = "alice", string? region = null, params string[] roles) =>
        new(name, roles.ToHashSet(),
            region is null ? new Dictionary<string, string>() : new Dictionary<string, string> { ["region"] = region });

    public static QueryEngine Engine(IQueryCompiler? compiler = null) =>
        new(Model, compiler ?? QueryCompilers.SqlKataSqlite());

    private static readonly object FileLock = new();

    /// <summary>Prints to the test log and appends to compiled-sql.txt (pasted into FINDINGS.md).</summary>
    public static void Dump(ITestOutputHelper output, string title, CompiledQuery q)
    {
        var text = $"### {title}{Environment.NewLine}{q.Data}{Environment.NewLine}{q.Count}{Environment.NewLine}";
        output.WriteLine(text);
        lock (FileLock) File.AppendAllText(Path.Combine(Dir, "compiled-sql.txt"), text + Environment.NewLine);
    }

    public static long[] Ids(QueryResult r, string key = "id") => r.Rows.Select(x => (long)x[key]!).ToArray();
    public static string[] Numbers(QueryResult r) => r.Rows.Select(x => (string)x["number"]!).ToArray();
}
