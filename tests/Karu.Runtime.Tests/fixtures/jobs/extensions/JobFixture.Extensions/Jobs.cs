using Karu.Extensions.Sdk;

namespace JobFixture.Extensions;

/// <summary>Reads the active products and runs Catalogue.RefreshPremium on each (the ordinary job of the sample's shape).</summary>
public sealed class EverySecond : ScheduledJob
{
    public override Task Run(JobContext context)
    {
        foreach (var row in context.Query("Catalogue.ActiveProducts").Rows)
            context.Run("Catalogue.RefreshPremium", row.Id);
        return Task.CompletedTask;
    }
}

/// <summary>Throws InvalidOperationException("stock feed missing") on the first run of the host, then succeeds. Each run is a new
/// instance, so the count is static.</summary>
public sealed class FailsOnce : ScheduledJob
{
    private static int _runs;

    public override Task Run(JobContext context)
    {
        if (Interlocked.Increment(ref _runs) == 1) throw new InvalidOperationException("stock feed missing");
        context.Query("Catalogue.ActiveProducts");
        return Task.CompletedTask;
    }
}

/// <summary>Takes three seconds (or until the host stops).</summary>
public sealed class ThreeSeconds : ScheduledJob
{
    public override async Task Run(JobContext context) => await Task.Delay(TimeSpan.FromSeconds(3), context.CancellationToken);
}
