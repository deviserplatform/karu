using System.Collections.Concurrent;
using System.Data;
using System.Data.Common;
using Microsoft.Data.SqlClient;

namespace Karu.Data.SqlServer;

/// <summary>
/// The read snapshot (design D11): a <see cref="IsolationLevel.Snapshot"/> transaction that does not wait for open writers.
/// SqlClient leaves the isolation level on the connection when it goes back to the pool, so a later statement outside a
/// transaction on that pooled connection would run at SNAPSHOT. The reset to READ COMMITTED must therefore happen once per
/// snapshot read, and never leak into the next unit of work.
/// <para>
/// The reset cannot hang on Commit, Rollback and Dispose: a <see cref="SqlCommand"/> accepts only a <see cref="SqlTransaction"/>
/// (a wrapping <see cref="DbTransaction"/> throws <see cref="InvalidCastException"/> as soon as Dapper assigns it), so
/// <see cref="Begin"/> returns the driver's own transaction and remembers the physical connection
/// (<see cref="SqlConnection.ClientConnectionId"/>, which a pooled connection keeps). <see cref="SqlServerConnectionFactory.Open"/>
/// calls <see cref="ResetIfLeaked"/> on every connection it hands out, which sends the reset only for a remembered connection and
/// so costs a set lookup, and a round trip only after a snapshot read.
/// </para>
/// </summary>
internal static class SnapshotReadTransaction
{
    /// <summary>The physical connections that began a snapshot transaction and have not been reset since. Shared by every provider,
    /// because the driver pools by connection string, not by provider.</summary>
    private static readonly ConcurrentDictionary<Guid, byte> Leaked = new();

    /// <summary>Begins the snapshot transaction on <paramref name="connection"/> and remembers its physical connection.</summary>
    internal static DbTransaction Begin(DbConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (connection is SqlConnection sql) Leaked[sql.ClientConnectionId] = 0;
        return connection.BeginTransaction(IsolationLevel.Snapshot);
    }

    /// <summary>Sets a pooled connection that ended a snapshot transaction back to READ COMMITTED, once; does nothing for any other.</summary>
    internal static void ResetIfLeaked(DbConnection connection)
    {
        if (connection is not SqlConnection sql || !Leaked.TryRemove(sql.ClientConnectionId, out _)) return;
        using var command = connection.CreateCommand();
        command.CommandText = "SET TRANSACTION ISOLATION LEVEL READ COMMITTED";
        command.ExecuteNonQuery();
    }
}
