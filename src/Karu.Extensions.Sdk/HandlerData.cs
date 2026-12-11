namespace Karu.Extensions.Sdk;

/// <summary>Transaction-scoped capabilities explicitly granted to one command-handler contract.
/// Calls are service operations, not public API authorization. The root command remains caller-authorized.</summary>
public interface IHandlerData
{
    HandlerQueryResult Query(string query, IReadOnlyDictionary<string, object?>? parameters = null, int page = 1, int size = 100);
    /// <summary>Creates a record and returns its key. <c>long id = data.Create(...)</c> still compiles for an
    /// integer-keyed entity (the key converts implicitly to <see cref="long"/>); for a uuid or string key, read it as a
    /// <see cref="RecordKey"/>. An entity with an assigned key takes it as the <c>id</c> value.</summary>
    RecordKey Create(string entity, IReadOnlyDictionary<string, object?> values);

    /// <summary>Runs a custom command on the record with this key (an integer, uuid or string key).</summary>
    void Run(string command, RecordKey key, IReadOnlyDictionary<string, object?>? input = null);

    /// <summary>Runs a custom command on an integer-keyed record; forwards to the <see cref="RecordKey"/> overload.</summary>
    void Run(string command, long id, IReadOnlyDictionary<string, object?>? input = null) =>
        Run(command, RecordKey.Of(id), input);

    /// <summary>As the <see cref="long"/> overload, for an int id (an overload of its own, so that an int argument is not
    /// ambiguous between the <see cref="long"/> and <see cref="RecordKey"/> overloads).</summary>
    void Run(string command, int id, IReadOnlyDictionary<string, object?>? input = null) =>
        Run(command, RecordKey.Of((long)id), input);
}

/// <summary>Helpers over <see cref="IHandlerData"/>; the generated typed handler data methods use them (ADR-0038).</summary>
public static class HandlerDataExtensions
{
    /// <summary>The largest page the runtime serves.</summary>
    const int PageSize = 100;

    /// <summary>Every row of a handler data query, in its order: pages of 100 from page 1 until the rows reach the
    /// total or a page is empty.</summary>
    public static IReadOnlyList<EntityRecord> QueryAll(this IHandlerData data, string query, IReadOnlyDictionary<string, object?>? parameters = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        var rows = new List<EntityRecord>();
        for (var page = 1; ; page++)
        {
            var result = data.Query(query, parameters, page, PageSize);
            rows.AddRange(result.Rows);
            if (rows.Count >= result.Total || result.Rows.Count == 0) return rows;
        }
    }
}

/// <summary>Typed source records, ordered by the named query, and the total before pagination.</summary>
public sealed record HandlerQueryResult(IReadOnlyList<EntityRecord> Rows, int Total);

/// <summary>Request-local services; never shared across invocations.</summary>
public sealed record HandlerServices(IHandlerData Data, string? User, DateTime UtcNow);

/// <summary>A refused nested operation. Catching this exception does not permit the root transaction to commit.</summary>
public sealed class HandlerDataException(string message) : Exception(message);
