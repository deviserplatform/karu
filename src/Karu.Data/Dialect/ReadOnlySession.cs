using System.Data.Common;

namespace Karu.Data.Dialect;

/// <summary>
/// A connection with one open transaction in which the database refuses writes (design D10). <see cref="Dispose"/>
/// rolls the transaction back (a rollback failure is ignored, the connection is going away) and disposes both.
/// </summary>
public sealed class ReadOnlySession(DbConnection connection, DbTransaction transaction) : IDisposable
{
    private bool _disposed;

    public DbConnection Connection { get; } = connection;

    public DbTransaction Transaction { get; } = transaction;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { Transaction.Rollback(); }
        catch (Exception ex) when (ex is DbException or InvalidOperationException) { /* connection already unusable */ }
        finally
        {
            Transaction.Dispose();
            Connection.Dispose();
        }
    }
}
