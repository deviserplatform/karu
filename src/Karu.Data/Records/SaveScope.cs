using System.Data.Common;
using Karu.Data.Platform;
using Karu.Metamodel;

namespace Karu.Data.Records;

/// <summary>A caller-owned unit of work. Only root wrappers acquire a gate and commit/roll back/read back.
/// Completion and subscriber cores reuse this connection/transaction; scopes never own or dispose them.
/// Platform authority is internal provenance, not a Caller role or unrestricted access.</summary>
internal sealed class SaveScope
{
    public SaveScope(DbConnection connection, DbTransaction transaction, Caller caller, SavePipeline pipeline,
        string? modelCommit = null, PlatformUser? initiatingActor = null)
        : this(connection, transaction, caller, pipeline, 0, [], null, null, modelCommit, initiatingActor, new ApprovalChainState(), null, new RequestState()) { }

    private SaveScope(DbConnection connection, DbTransaction transaction, Caller caller, SavePipeline pipeline,
        int depth, IReadOnlyList<string> events, string? subscriber, TrustedExecution? platformOrigin,
        string? modelCommit, PlatformUser? initiatingActor, ApprovalChainState approvalChain, long? causeEntryId, RequestState request)
    {
        Connection = connection;
        Transaction = transaction;
        Caller = caller;
        Pipeline = pipeline;
        Depth = depth;
        Events = events;
        Subscriber = subscriber;
        PlatformOrigin = platformOrigin;
        ModelCommit = modelCommit;
        InitiatingActor = initiatingActor;
        ApprovalChain = approvalChain;
        CauseEntryId = causeEntryId;
        Request = request;
    }

    public DbConnection Connection { get; }
    public DbTransaction Transaction { get; }
    /// <summary>The real initiating caller for $user, even in no-role mode and trusted completion.</summary>
    public Caller Caller { get; }
    public SavePipeline Pipeline { get; }
    /// <summary>Event depth only. Approval activations/completions use the separate shared counter.</summary>
    public int Depth { get; }
    public IReadOnlyList<string> Events { get; }
    public string? Subscriber { get; }
    public string? ModelCommit { get; }
    public PlatformUser? InitiatingActor { get; }
    public ApprovalChainState ApprovalChain { get; }
    /// <summary>The audit entry of the write that caused this scope's writes (a subscriber's, via the emitting core's
    /// entry); null for a request's own writes. Carried into nested scopes (add-conditions-audit-row-filter D11).</summary>
    public long? CauseEntryId { get; }
    /// <summary>The root write's request id and handler-run counter, shared by every nested scope (connector-ports D10).</summary>
    public RequestState Request { get; }
    internal TrustedExecution? PlatformOrigin { get; }
    /// <summary><paramref name="Job"/> names the scheduled job that started a job scope (scheduled-jobs D8); it never carries an
    /// approval correlation, so a job scope can run System commands but never complete an approval.</summary>
    internal sealed record TrustedExecution(string? InitiatingSubject, string? ModelCommit, long? AuditCorrelation, string? Job = null);

    public SaveScope Nested(string? @event = null, string? subscriber = null) =>
        new(Connection, Transaction, Caller, Pipeline, Depth + 1, @event is null ? Events : [.. Events, @event],
            subscriber ?? Subscriber, PlatformOrigin, ModelCommit, InitiatingActor, ApprovalChain, CauseEntryId, Request);

    /// <summary>Only platform code can select this origin. It bypasses authorization only, not business checks.
    /// It never increments event depth, changes the actor, opens a connection or commits.</summary>
    internal SaveScope AsTrustedPlatform(long? requestId = null) =>
        new(Connection, Transaction, Caller, Pipeline, Depth, Events, Subscriber,
            new TrustedExecution(InitiatingActor?.Subject, ModelCommit, requestId ?? PlatformOrigin?.AuditCorrelation, PlatformOrigin?.Job),
            ModelCommit, InitiatingActor, ApprovalChain, CauseEntryId, Request);

    /// <summary>The scope of a command run by the scheduled job <paramref name="job"/>: platform origin without an initiating
    /// actor or approval correlation. Subscribers' nested scopes keep the origin, so their writes are audited as System.</summary>
    internal SaveScope AsJob(string job)
    {
        if (string.IsNullOrEmpty(job)) throw new ArgumentException("A job name is required.", nameof(job));
        return new(Connection, Transaction, Caller, Pipeline, Depth, Events, Subscriber,
            new TrustedExecution(null, ModelCommit, null, job), ModelCommit, null, ApprovalChain, CauseEntryId, Request);
    }

    /// <summary>The same scope whose nested scopes name <paramref name="entryId"/> as their cause; this scope itself
    /// when it is null. Used by the cores to fire events after their audit entry.</summary>
    internal SaveScope WithCause(long? entryId) =>
        entryId is null ? this : new(Connection, Transaction, Caller, Pipeline, Depth, Events, Subscriber, PlatformOrigin,
            ModelCommit, InitiatingActor, ApprovalChain, entryId, Request);
}

/// <summary>Total approval activations/completions in a root transaction, shared by every nested scope.
/// A later failed operation rolls the whole root back; no separate extension/pipeline retry is allowed.</summary>
internal sealed class ApprovalChainState
{
    public const int Maximum = 16;
    private readonly List<string> _chain = [];
    public void Advance(string definition)
    {
        _chain.Add(definition);
        if (_chain.Count > Maximum)
            throw new ExtensionFailedException(definition,
                $"Approval chain exceeds {Maximum} activations/completions: {string.Join(" → ", _chain)}");
    }
}

/// <summary>The identity of one root write: a request id (a version 7 GUID, 32 hex digits) and the count of handler runs
/// made so far, shared by every nested scope (connector-ports D10).</summary>
internal sealed class RequestState
{
    private int _invocations;
    public string? DataFailure { get; set; }
    public List<long> PendingAuditCauses { get; } = [];
    public string Id { get; } = Guid.CreateVersion7().ToString("N");
    /// <summary>1 for the first handler run of the root write, then 2, 3 ...</summary>
    public int NextInvocation() => ++_invocations;
}
