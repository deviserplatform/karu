using Karu.Extensions.Sdk;

namespace Catalogue.Extensions;

/// <summary>
/// The nightly job (infra/jobs.yaml): reads <c>Catalogue.ActiveProducts</c> page by page (100 rows, until a short page)
/// and runs <c>Catalogue.RefreshPremium</c> on every product, so the stored premium flag follows the current
/// <see cref="IsPremium"/> code. A refused command is counted, not thrown; the run stops between pages when cancelled.
/// </summary>
public sealed class RefreshPremiumFlags : ScheduledJob
{
    const int PageSize = 100;

    /// <summary>How many products the last run could not refresh because the command was refused.</summary>
    public int Refused { get; private set; }

    public override Task Run(JobContext context)
    {
        Refused = 0;
        for (var page = 1; ; page++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            var rows = context.Query("Catalogue.ActiveProducts", page, PageSize).Rows;
            foreach (var row in rows)
                if (!context.Run("Catalogue.RefreshPremium", row.Id).Ok) Refused++;
            if (rows.Count < PageSize) break;
        }
        return Task.CompletedTask;
    }
}
