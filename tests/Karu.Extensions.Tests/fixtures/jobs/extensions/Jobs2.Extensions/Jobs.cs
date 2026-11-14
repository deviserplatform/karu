using Karu.Extensions.Sdk;

namespace Jobs2.Extensions;

public sealed class SharedJob : ScheduledJob
{
    public override Task Run(JobContext context) => Task.CompletedTask;
}
