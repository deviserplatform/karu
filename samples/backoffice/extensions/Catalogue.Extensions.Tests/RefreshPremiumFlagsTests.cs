using Karu.Extensions.Sdk;
using Karu.Extensions.Testing;

namespace Catalogue.Extensions.Tests;

/// <summary>Unit tests of the sample job RefreshPremiumFlags and its handler, through FakeJobContext (no database).</summary>
public class RefreshPremiumFlagsTests
{
    static readonly ExtensionTestHost Host = ExtensionTestHost.Load(FindModelFolder(), typeof(IsPremium).Assembly);

    static string FindModelFolder()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) return Path.Combine(dir.FullName, "samples", "backoffice");
        throw new InvalidOperationException($"No Karu.slnx above {AppContext.BaseDirectory}");
    }

    static IReadOnlyDictionary<string, object?>[] Products(int from, int count) =>
        Enumerable.Range(from, count).Select(i => (IReadOnlyDictionary<string, object?>)new Dictionary<string, object?> { ["id"] = (long)i, ["sku"] = "P" + i }).ToArray();

    // extension-sdk "Unit test of the sample job"
    [Fact]
    public async Task Two_products_give_two_refresh_calls_in_order()
    {
        var context = Host.JobContext("RefreshPremiumFlags");
        context.OnQuery("Catalogue.ActiveProducts", Products(7, 2));
        var job = new RefreshPremiumFlags();

        await Host.RunJob(job, context);

        Assert.Equal([("Catalogue.RefreshPremium", 7L), ("Catalogue.RefreshPremium", 8L)], context.Calls.Select(c => (c.Command, c.Id)));
        Assert.Equal(0, job.Refused);
    }

    [Fact]
    public async Task Two_pages_of_100_and_3_rows_read_three_pages()
    {
        var context = Host.JobContext("RefreshPremiumFlags");
        context.OnQuery("Catalogue.ActiveProducts", Products(1, 203));

        await Host.RunJob(new RefreshPremiumFlags(), context);

        Assert.Equal(203, context.Calls.Count);
        Assert.Equal(Enumerable.Range(1, 203).Select(i => (long)i), context.Calls.Select(c => c.Id));
        Assert.Equal([1, 2, 3], context.QueryCalls.Select(q => q.Page));
        Assert.All(context.QueryCalls, q => Assert.Equal(100, q.Size));
    }

    [Fact]
    public async Task A_refused_command_is_counted_and_the_run_goes_on()
    {
        var context = Host.JobContext("RefreshPremiumFlags");
        context.OnQuery("Catalogue.ActiveProducts", Products(1, 3));
        context.OnRun("Catalogue.RefreshPremium", (id, _) => id == 2
            ? new JobCommandResult(JobCommandStatus.Invalid, [new JobFieldError("warrantyMonths", "rule", "Premium products need at least 12 warranty months.")])
            : JobCommandResult.Success());
        var job = new RefreshPremiumFlags();

        await Host.RunJob(job, context);

        Assert.Equal([1L, 2L, 3L], context.Calls.Select(c => c.Id));
        Assert.Equal(1, job.Refused);
    }

    [Fact]
    public async Task A_cancelled_token_stops_the_run_between_pages()
    {
        using var cts = new CancellationTokenSource();
        var context = Host.JobContext("RefreshPremiumFlags");
        context.Cancellation = cts.Token;
        context.OnQuery("Catalogue.ActiveProducts", Products(1, 250));
        context.OnRun("Catalogue.RefreshPremium", (id, _) =>
        {
            if (id == 100) cts.Cancel();   // the first page is finished, the second is never read
            return JobCommandResult.Success();
        });

        var error = await Assert.ThrowsAsync<ExtensionTestException>(() => Host.RunJob(new RefreshPremiumFlags(), context));

        Assert.StartsWith("OperationCanceledException:", error.Message);
        Assert.Equal(100, context.Calls.Count);
        Assert.Single(context.QueryCalls);
    }

    [Fact]
    public async Task No_active_products_runs_no_command()
    {
        var context = Host.JobContext("RefreshPremiumFlags");
        await Host.RunJob(new RefreshPremiumFlags(), context);
        Assert.Empty(context.Calls);
        Assert.Single(context.QueryCalls);
    }

    // RecalculatePremium returns no change; the stored premium comes from IsPremium, which the platform recomputes on save.
    [Theory]
    [InlineData(1500.00, true)]
    [InlineData(999.99, false)]
    public void Recalculate_changes_nothing_and_premium_follows_IsPremium(double price, bool premium)
    {
        var product = Host.Record("Catalogue.Product", new() { ["price"] = (decimal)price, ["warrantyMonths"] = 24, ["premium"] = !premium });

        var outcome = Host.Handle("Catalogue.RefreshPremium", product, Host.Input("Catalogue.RefreshPremium", new()));

        Assert.True(outcome.Valid);
        Assert.Empty(outcome.Errors);
        Assert.Empty(outcome.Changes);
        // The stored flag the platform writes after the command is IsPremium of the unchanged row.
        var current = Host.Record("Catalogue.Product", new() { ["price"] = (decimal)price, ["warrantyMonths"] = 24 });
        Assert.Equal(premium, Host.Calculate<bool>("Catalogue.IsPremium", current));
    }
}
