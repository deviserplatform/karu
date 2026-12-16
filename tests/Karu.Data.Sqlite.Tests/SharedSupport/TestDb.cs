using System.Data.Common;
using Karu.Data.Dialect;
using Karu.Data.Sqlite;

namespace Karu.Tests;

/// <summary>
/// A fresh, empty database of this provider for one test (SQLite: a temp file; deleted by <see cref="Dispose"/>). Two
/// instances are two separate databases. Shared test classes hold it only in <c>[DbFact]</c>/<c>[DbTheory]</c> tests.
/// </summary>
public sealed class TestDb : IDisposable
{
    private readonly Karu.Data.Sqlite.Tests.TestSupport.TempDb _db = new();

    /// <summary>The provider bound to this database.</summary>
    public IDialectProvider Provider => _db.Provider;

    /// <summary>A new open connection to this database; the caller disposes it.</summary>
    public DbConnection Open() => Provider.Connections.Open();

    /// <summary>A further provider (own connection pool) on the same database.</summary>
    public IDialectProvider NewProvider() => new SqliteProvider(_db.Path);

    /// <summary>True while the database file exists; also valid after <see cref="Dispose"/>.</summary>
    public bool Exists() => File.Exists(_db.Path);

    public void Dispose() => _db.Dispose();
}
