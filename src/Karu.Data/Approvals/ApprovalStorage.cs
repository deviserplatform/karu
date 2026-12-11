using System.Data.Common;
using System.Globalization;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Platform;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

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
    /// <summary>The text a platform record key column holds: the canonical key text.</summary>
    internal static string KeyText(RecordKey key) => key.Text;

    /// <summary>The key a platform record key column holds. The column keeps no key type, so the type is guessed from the text
    /// (a positive whole number is an integer key, a canonical lowercase uuid a uuid key, anything else a string key);
    /// a reader that knows the entity re-types it with <see cref="Typed"/>.</summary>
    internal static RecordKey Key(IDictionary<string, object?> row, string name) => StoredKey(Text(row, name));

    internal static RecordKey StoredKey(string text)
    {
        if (RecordKey.TryParse(text, RecordKeyPartType.Integer, out var number) && number is not null) return number;
        if (RecordKey.TryParse(text, RecordKeyPartType.Uuid, out var uuid) && uuid is not null) return uuid;
        return RecordKey.Of(text);
    }

    /// <summary>The stored key as the key type of <paramref name="entity"/>; an <see cref="InvalidOperationException"/> when
    /// the text is not a key of that entity.</summary>
    internal static RecordKey Typed(EntityDef entity, RecordKey stored) =>
        SavePipeline.NormalizeKey(entity, stored)
        ?? throw new InvalidOperationException($"The stored record key '{stored.Text}' is not a key of {entity.QualifiedName}.");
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
