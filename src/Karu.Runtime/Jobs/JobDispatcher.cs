using System.Collections.Concurrent;
using Karu.Data.Jobs;

namespace Karu.Runtime.Jobs;

/// <summary>What one scheduled job does: its name, Quartz cron (UTC) and the body that runs it through the job runner.</summary>
/// <param name="Name">The Quartz job name: the model's job name or <c>karu.ApprovalEscalation</c>.</param>
/// <param name="Cron">Quartz cron expression with a seconds field, read in UTC.</param>
/// <param name="Run">One run, through <see cref="JobRunner"/>; never throws for a job failure.</param>
public sealed record JobPlanEntry(string Name, string Cron, Func<CancellationToken, Task<JobRunOutcome>> Run);

/// <summary>The job set of a host (add-jobs-and-escalation D12). Names are unique.</summary>
public sealed class JobPlan
{
    public JobPlan(IEnumerable<JobPlanEntry> entries)
    {
        Entries = entries.ToList();
        var duplicate = Entries.GroupBy(e => e.Name, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null) throw new ArgumentException($"Job '{duplicate.Key}' is in the plan twice.", nameof(entries));
    }

    public IReadOnlyList<JobPlanEntry> Entries { get; }

    public static JobPlan Empty { get; } = new([]);
}

/// <summary>
/// Name to body map the one Quartz job class calls (design D12). Replacing an entry takes effect for the next fire, so a
/// changed contract needs no new Quartz job; a run in progress keeps the body it started with. Also remembers when each job
/// last finished, so a fire that was due while the previous run was going is dropped instead of run late.
/// </summary>
public sealed class JobDispatcher(TimeProvider time)
{
    private readonly ConcurrentDictionary<string, Func<CancellationToken, Task<JobRunOutcome>>> _bodies = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _lastFinished = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<JobRunOutcome>> _tickets = new(StringComparer.Ordinal);

    /// <summary>Makes <paramref name="plan"/> the job set: unknown names are forgotten, the others take the new body.</summary>
    public void Replace(JobPlan plan)
    {
        foreach (var name in _bodies.Keys.Where(n => plan.Entries.All(e => e.Name != n)).ToList())
        {
            _bodies.TryRemove(name, out _);
            _lastFinished.TryRemove(name, out _);
        }
        foreach (var entry in plan.Entries) _bodies[entry.Name] = entry.Run;
    }

    /// <summary>True when <paramref name="name"/> is in the current job set.</summary>
    public bool Has(string name) => _bodies.ContainsKey(name);

    /// <summary>Registers interest in the run a manual trigger (<see cref="JobHost.TriggerNow"/>) will start.</summary>
    internal (string Ticket, Task<JobRunOutcome> Outcome) Expect()
    {
        var ticket = Guid.NewGuid().ToString("N");
        var source = new TaskCompletionSource<JobRunOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        _tickets[ticket] = source;
        return (ticket, source.Task);
    }

    internal void Forget(string ticket) => _tickets.TryRemove(ticket, out _);

    /// <summary>Runs <paramref name="name"/> once. <paramref name="scheduledFor"/> is the fire time the schedule wanted (null for
    /// a manual trigger); a scheduled fire that is not after the end of the job's last run was missed while that run was going
    /// and is not run. Returns null for a name that is no longer in the job set or a dropped fire.</summary>
    public async Task<JobRunOutcome?> Dispatch(string name, DateTimeOffset? scheduledFor, string? ticket, CancellationToken cancellationToken)
    {
        TaskCompletionSource<JobRunOutcome>? source = null;
        if (ticket is not null) _tickets.TryRemove(ticket, out source);
        try
        {
            if (!_bodies.TryGetValue(name, out var body))
            {
                source?.TrySetException(new InvalidOperationException($"Job {name} is not in the job set."));
                return null;
            }
            if (scheduledFor is { } due && ticket is null && _lastFinished.TryGetValue(name, out var finished) && due <= finished)
                return null;
            var outcome = await body(cancellationToken).ConfigureAwait(false);
            if (outcome.State != JobRunState.Skipped) _lastFinished[name] = time.GetUtcNow();
            source?.TrySetResult(outcome);
            return outcome;
        }
        catch (Exception error)
        {
            source?.TrySetException(error);
            throw;
        }
    }
}
