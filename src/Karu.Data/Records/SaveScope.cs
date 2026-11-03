using System.Data.Common;
using Karu.Metamodel;

namespace Karu.Data.Records;

/// <summary>
/// One save's connection, transaction and caller (add-handlers-and-events D7). The public wrappers of
/// <see cref="RecordService"/> and <c>CommandService</c> open the connection and transaction, build the scope at
/// depth 0 and own commit, rollback and read-back; the <see cref="SavePipeline"/> cores only write inside it.
/// Nested writes (subscriber writes, D8) run in <see cref="Nested"/>: the same connection, transaction, caller and
/// pipeline, one level deeper.
/// </summary>
internal sealed class SaveScope
{
    public SaveScope(DbConnection connection, DbTransaction transaction, Caller caller, SavePipeline pipeline)
        : this(connection, transaction, caller, pipeline, 0, [], null)
    {
    }

    private SaveScope(DbConnection connection, DbTransaction transaction, Caller caller, SavePipeline pipeline, int depth,
        IReadOnlyList<string> events, string? subscriber)
    {
        Connection = connection;
        Transaction = transaction;
        Caller = caller;
        Pipeline = pipeline;
        Depth = depth;
        Events = events;
        Subscriber = subscriber;
    }

    public DbConnection Connection { get; }

    public DbTransaction Transaction { get; }

    /// <summary>The request's caller (<c>$user</c> of <c>sets</c>); <see cref="Caller.Unrestricted"/> when none was given.</summary>
    public Caller Caller { get; }

    /// <summary>The pipeline whose cores write in this scope.</summary>
    public SavePipeline Pipeline { get; }

    /// <summary>0 for the request's own write; each <see cref="Nested"/> level adds 1.</summary>
    public int Depth { get; }

    /// <summary>The qualified names of the events whose subscribers' writes led to this scope, outermost first (empty for
    /// the request's own write; D8 names this chain when events nest too deep).</summary>
    public IReadOnlyList<string> Events { get; }

    /// <summary>The qualified subscriber (event handler) whose write runs in this scope; null for the request's own
    /// write.</summary>
    public string? Subscriber { get; }

    /// <summary>A scope for a write made by this one: same connection, transaction, caller and pipeline, depth + 1.</summary>
    /// <param name="event">The event whose subscriber makes the write (appended to <see cref="Events"/>).</param>
    /// <param name="subscriber">That subscriber (<see cref="Subscriber"/> of the nested scope).</param>
    public SaveScope Nested(string? @event = null, string? subscriber = null) =>
        new(Connection, Transaction, Caller, Pipeline, Depth + 1, @event is null ? Events : [.. Events, @event], subscriber ?? Subscriber);
}
