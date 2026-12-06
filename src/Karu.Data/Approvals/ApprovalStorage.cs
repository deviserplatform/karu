using System.Data.Common;
using System.Globalization;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Platform;

namespace Karu.Data.Approvals;

/// <summary>Shared provider-neutral execution/conversion. Callers own the transaction; never query after a failed statement.</summary>
internal static class ApprovalStorage
{
    internal static void CheckScope(DbConnection connection, DbTransaction transaction)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        if (!ReferenceEquals(transaction.Connection, connection))
            throw new ArgumentException("Transaction must belong to the supplied connection.", nameof(transaction));
    }

    internal static object Timestamp(IDialectProvider provider, DateTime value)
    {
        if (value.Kind != DateTimeKind.Utc) throw new ArgumentException("Approval timestamps must be UTC.", nameof(value));
        return provider.PlatformSql.Timestamp(new DateTime(value.Ticks - value.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc));
    }

    internal static DateTime Utc(object value) => value switch
    {
        DateTime date => DateTime.SpecifyKind(date, DateTimeKind.Utc),
        DateTimeOffset date => date.UtcDateTime,
        string text => DateTime.ParseExact(text, "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal),
        _ => throw new InvalidOperationException("Unsupported approval timestamp storage value.")
    };

    internal static long Id(IDictionary<string, object?> row, string name = "id") => Convert.ToInt64(row[name], CultureInfo.InvariantCulture);
    internal static string Text(IDictionary<string, object?> row, string name) => (string)row[name]!;
    internal static DateTime? OptionalTime(IDictionary<string, object?> row, string name) => row[name] is { } value ? Utc(value) : null;

    internal static IReadOnlyList<IDictionary<string, object?>> Read(IDialectProvider provider, DbConnection connection, DbTransaction transaction, PlatformQuery query)
    {
        CheckScope(connection, transaction);
        var sql = provider.QueryCompiler.Compile(query);
        return connection.Query(sql.Sql, sql.Parameters, transaction).Cast<IDictionary<string, object?>>().ToArray();
    }

    internal static long Insert(IDialectProvider provider, DbConnection connection, DbTransaction transaction, PlatformTable table, IReadOnlyDictionary<string, object?> values)
    {
        CheckScope(connection, transaction);
        var sql = provider.PlatformSql.Insert(new(table, values));
        return connection.QuerySingle<long>(sql.Sql, sql.Parameters, transaction);
    }

    internal static int Update(IDialectProvider provider, DbConnection connection, DbTransaction transaction, PlatformUpdate update)
    {
        CheckScope(connection, transaction);
        var sql = provider.QueryCompiler.Compile(update);
        return connection.Execute(sql.Sql, sql.Parameters, transaction);
    }
}
