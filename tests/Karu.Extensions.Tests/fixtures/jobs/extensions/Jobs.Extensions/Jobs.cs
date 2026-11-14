using Karu.Extensions.Sdk;

namespace Jobs.Extensions;

/// <summary>The good job of the jobs fixture.</summary>
public sealed class RefreshPremiumFlags : ScheduledJob
{
    public override Task Run(JobContext context) => Task.CompletedTask;
}

public abstract class AbstractJob : ScheduledJob
{
}

internal sealed class HiddenJob : ScheduledJob
{
    public override Task Run(JobContext context) => Task.CompletedTask;
}

public sealed class NoDefaultConstructorJob : ScheduledJob
{
    public NoDefaultConstructorJob(string name) { Name = name; }
    public string Name { get; }
    public override Task Run(JobContext context) => Task.CompletedTask;
}

public sealed class ThrowingJob : ScheduledJob
{
    public ThrowingJob() => throw new InvalidOperationException("The job cannot start.");
    public override Task Run(JobContext context) => Task.CompletedTask;
}

/// <summary>Not a job: named like a contract of the "not a job" case but without the base class.</summary>
public sealed class NotAJob
{
    public Task Run(JobContext context) => Task.CompletedTask;
}

/// <summary>Also in Jobs2.Extensions: a contract named SharedJob is ambiguous.</summary>
public sealed class SharedJob : ScheduledJob
{
    public override Task Run(JobContext context) => Task.CompletedTask;
}
