namespace Karu.Extensions.Sdk;

/// <summary>Transaction-scoped capabilities explicitly granted to one command-handler contract.
/// Calls are service operations, not public API authorization. The root command remains caller-authorized.</summary>
public interface IHandlerData
{
    HandlerQueryResult Query(string query, IReadOnlyDictionary<string, object?>? parameters = null, int page = 1, int size = 100);
    long Create(string entity, IReadOnlyDictionary<string, object?> values);
    void Run(string command, long id, IReadOnlyDictionary<string, object?>? input = null);
}

/// <summary>Typed source records, ordered by the named query, and the total before pagination.</summary>
public sealed record HandlerQueryResult(IReadOnlyList<EntityRecord> Rows, int Total);

/// <summary>Request-local services; never shared across invocations.</summary>
public sealed record HandlerServices(IHandlerData Data, string? User, DateTime UtcNow);

/// <summary>A refused nested operation. Catching this exception does not permit the root transaction to commit.</summary>
public sealed class HandlerDataException(string message) : Exception(message);
