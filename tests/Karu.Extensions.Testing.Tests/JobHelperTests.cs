using Karu.Extensions.Sdk;
using Karu.Extensions.Testing;

namespace Karu.Extensions.Testing.Tests;

/// <summary>The job helpers (add-jobs-and-escalation design D13) over the fixtures/jobs model. The job classes are defined
/// here and passed to RunJob; the model has job contracts and no extension assembly with job classes.</summary>
public class JobHelperTests
{
    const string Active = "Catalogue.ActiveProducts";
    const string Refresh = "Catalogue.RefreshPremium";

    static readonly string Root = FindRepoRoot();
    static readonly string Model = Path.Combine(Root, "tests", "Karu.Extensions.Testing.Tests", "fixtures", "jobs");

    static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) return dir.FullName;
        throw new InvalidOperationException($"No Karu.slnx above {AppContext.BaseDirectory}");
    }

    // An assembly without extension classes (the fixture model has none): Load needs none for job contracts.
    static ExtensionTestHost Host() => ExtensionTestHost.Load(Model, typeof(Karu.Metamodel.AppModel).Assembly);

    static Dictionary<string, object?> Row(long id, string sku) => new() { ["id"] = id, ["sku"] = sku, ["price"] = 10.50m };

    // ---- 9.1 the fake context

    [Fact]
    public void Load_reads_the_job_contracts_without_job_classes()
    {
        var context = Host().JobContext("RefreshPremiumFlags");
        Assert.Equal("RefreshPremiumFlags", context.Contract);
        Assert.Equal("NightlyPremiumRefresh", context.Job);
        Assert.Equal(0, context.RunId);
        Assert.Equal(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), context.UtcNow);
        Assert.Equal(DateTimeKind.Utc, context.UtcNow.Kind);
        Assert.False(context.CancellationToken.IsCancellationRequested);
        Assert.Equal("WeeklyReport", Host().JobContext("ReadOnlyReport").Job);
    }

    [Fact]
    public void Canned_rows_are_paged_by_the_fake()
    {
        var context = Host().JobContext("RefreshPremiumFlags");
        context.OnQuery(Active, Row(7, "A"), Row(8, "B"), Row(9, "C"));

        var first = context.Query(Active, 1, 2);
        Assert.Equal(3, first.Total);
        Assert.Equal((1, 2), (first.Page, first.Size));
        Assert.Equal([7L, 8L], first.Rows.Select(r => r.Id));
        Assert.Equal(["sku", "price"], first.Rows[0].Paths);
        Assert.Equal("A", first.Rows[0].Get<string>("sku"));
        Assert.Equal(10.50m, first.Rows[0].Get<decimal>("price"));

        var second = context.Query(Active, 2, 2);
        Assert.Equal([9L], second.Rows.Select(r => r.Id));
        Assert.Equal(3, second.Total);
        Assert.Empty(context.Query(Active, 3, 2).Rows);
        // the default is page 1 of 100
        Assert.Equal(3, context.Query(Active).Rows.Count);
        Assert.Equal([(Active, 1, 2), (Active, 2, 2), (Active, 3, 2), (Active, 1, 100)], context.QueryCalls);
    }

    [Fact]
    public void Rows_without_an_id_are_numbered_and_ready_rows_are_taken_as_they_are()
    {
        var context = Host().JobContext("RefreshPremiumFlags");
        context.OnQuery(Active, new Dictionary<string, object?> { ["sku"] = "A" }, new Dictionary<string, object?> { ["id"] = 5, ["sku"] = "B" });
        Assert.Equal([1L, 5L], context.Query(Active).Rows.Select(r => r.Id));

        context.OnQuery(Active, [new JobRow(42, ("sku", "Z"))]);
        Assert.Equal(42, Assert.Single(context.Query(Active).Rows).Id);
        context.OnQuery(Active);
        Assert.Equal(0, context.Query(Active).Total);
        Assert.Throws<ArgumentException>(() => context.OnQuery(Active, new Dictionary<string, object?> { ["id"] = "x" }));
    }

    [Fact]
    public void A_listed_query_without_rows_is_empty_and_paging_is_checked()
    {
        var context = Host().JobContext("RefreshPremiumFlags");
        var empty = context.Query(Active);
        Assert.Empty(empty.Rows);
        Assert.Equal(0, empty.Total);
        Assert.Equal(JobUsageException.PageSizeMessage, Assert.Throws<JobUsageException>(() => context.Query(Active, 1, 0)).Message);
        Assert.Equal("Page size must be from 1 to 100.", Assert.Throws<JobUsageException>(() => context.Query(Active, 1, 101)).Message);
        Assert.Equal("Page must be 1 or more.", Assert.Throws<JobUsageException>(() => context.Query(Active, 0, 10)).Message);
        Assert.Equal([(Active, 1, 100)], context.QueryCalls);
    }

    [Fact]
    public void Commands_are_recorded_in_order_and_answer_ok_by_default()
    {
        var context = Host().JobContext("RefreshPremiumFlags");
        var input = new Dictionary<string, object?> { ["why"] = "x" };
        Assert.True(context.Run(Refresh, 7).Ok);
        Assert.Equal(JobCommandResult.Success(), context.Run(Refresh, 3, input));
        Assert.Equal(
            [(Refresh, 7L, (IReadOnlyDictionary<string, object?>?)null), (Refresh, 3L, input)],
            context.Calls);
    }

    [Fact]
    public void A_configured_refusal_is_a_result_not_an_exception()
    {
        var context = Host().JobContext("RefreshPremiumFlags");
        var refusal = new JobCommandResult(JobCommandStatus.Invalid, [new JobFieldError("price", "min", "Too low.")]);
        context.OnRun(Refresh, (id, _) => id == 8 ? refusal : JobCommandResult.Success());

        Assert.True(context.Run(Refresh, 7).Ok);
        var result = context.Run(Refresh, 8);
        Assert.False(result.Ok);
        Assert.Equal("invalid", result.Status);
        Assert.Equal(new JobFieldError("price", "min", "Too low."), Assert.Single(result.Errors));
        Assert.Equal([7L, 8L], context.Calls.Select(c => c.Id));
    }

    [Fact]
    public void Clock_token_and_run_id_are_settable()
    {
        var context = Host().JobContext("RefreshPremiumFlags");
        context.Clock = new DateTime(2026, 3, 1, 2, 0, 0, DateTimeKind.Unspecified);
        Assert.Equal(new DateTime(2026, 3, 1, 2, 0, 0, DateTimeKind.Utc), context.UtcNow);
        Assert.Equal(DateTimeKind.Utc, context.UtcNow.Kind);
        context.Clock = new DateTime(2026, 3, 1, 2, 0, 0, DateTimeKind.Local);
        Assert.Equal(DateTimeKind.Utc, context.UtcNow.Kind);
        context.Id = 12;
        Assert.Equal(12, context.RunId);

        using var source = new CancellationTokenSource();
        context.Cancellation = source.Token;
        Assert.False(context.CancellationToken.IsCancellationRequested);
        source.Cancel();
        Assert.True(context.CancellationToken.IsCancellationRequested);
    }

    [Fact]
    public void An_unlisted_name_throws_the_runtime_message()
    {
        var context = Host().JobContext("RefreshPremiumFlags");
        var run = Assert.Throws<JobUsageException>(() => context.Run("Catalogue.PublishProduct", 1));
        Assert.Equal("RefreshPremiumFlags may not run Catalogue.PublishProduct; its contract lists the commands Catalogue.RefreshPremium.", run.Message);
        var read = Assert.Throws<JobUsageException>(() => context.Query("Catalogue.AllProducts"));
        Assert.Equal("RefreshPremiumFlags may not read Catalogue.AllProducts; its contract lists the queries Catalogue.ActiveProducts.", read.Message);
        Assert.Equal(read.Message, Assert.Throws<JobUsageException>(() => context.OnQuery("Catalogue.AllProducts")).Message);
        Assert.Equal(run.Message, Assert.Throws<JobUsageException>(() => context.OnRun("Catalogue.PublishProduct", (_, _) => JobCommandResult.Success())).Message);
        Assert.Empty(context.Calls);

        var none = Host().JobContext("ReadOnlyReport");
        Assert.Equal("ReadOnlyReport may not run Catalogue.RefreshPremium; its contract lists no commands.",
            Assert.Throws<JobUsageException>(() => none.Run(Refresh, 1)).Message);
        Assert.Equal("ReadOnlyReport may not read Catalogue.Nope; its contract lists the queries Catalogue.ActiveProducts, Catalogue.AllProducts.",
            Assert.Throws<JobUsageException>(() => none.Query("Catalogue.Nope")).Message);
    }

    // ---- 9.2 RunJob

    // The README's job example, as written there.
    public sealed class RefreshPremiumFlags : ScheduledJob
    {
        public override Task Run(JobContext context)
        {
            for (var page = 1; ; page++)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                var rows = context.Query("Catalogue.ActiveProducts", page, 100);
                foreach (var row in rows.Rows)
                {
                    var result = context.Run("Catalogue.RefreshPremium", row.Id);
                    if (!result.Ok)
                        throw new InvalidOperationException($"{row.Get<string>("sku")}: {result.Status}");
                }
                if (page * rows.Size >= rows.Total) break;
            }
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task RunJob_runs_the_job_against_the_fake()
    {
        var host = Host();
        var context = host.JobContext("RefreshPremiumFlags");
        context.OnQuery(Active, Row(7, "TV-55"), Row(8, "TV-65"));
        await host.RunJob(new RefreshPremiumFlags(), context);
        Assert.Equal([7L, 8L], context.Calls.Select(c => c.Id));
        Assert.All(context.Calls, c => Assert.Equal(Refresh, c.Command));
    }

    [Fact]
    public async Task RunJob_pages_through_every_row()
    {
        var host = Host();
        var context = host.JobContext("RefreshPremiumFlags");
        context.OnQuery(Active, Enumerable.Range(1, 250).Select(i => Row(i, "S" + i)).ToArray());
        await host.RunJob(new RefreshPremiumFlags(), context);
        Assert.Equal(250, context.Calls.Count);
        Assert.Equal([1, 2, 3], context.QueryCalls.Select(q => q.Page));
    }

    [Fact]
    public async Task A_job_exception_becomes_the_run_summary()
    {
        var host = Host();
        var context = host.JobContext("RefreshPremiumFlags");
        context.OnQuery(Active, Row(7, "TV-55"));
        context.OnRun(Refresh, (_, _) => new JobCommandResult(JobCommandStatus.Invalid, []));
        var e = await Assert.ThrowsAsync<ExtensionTestException>(() => host.RunJob(new RefreshPremiumFlags(), context));
        Assert.Equal("InvalidOperationException: TV-55: invalid", e.Message);
        Assert.Empty(e.Diagnostics);
    }

    sealed class Throwing(Exception error, bool asyncFailure) : ScheduledJob
    {
        public override Task Run(JobContext context) => asyncFailure ? Task.FromException(error) : throw error;
    }

    [Fact]
    public async Task Summary_unwraps_aggregates_and_is_cut_to_1000_characters()
    {
        var host = Host();
        var nested = new AggregateException(new AggregateException(new ArgumentException("deep")), new Exception("other"));
        foreach (var asyncFailure in new[] { true, false })
        {
            var e = await Assert.ThrowsAsync<ExtensionTestException>(() => host.RunJob(new Throwing(nested, asyncFailure), host.JobContext("RefreshPremiumFlags")));
            Assert.Equal("ArgumentException: deep", e.Message);
        }

        var longText = new string('x', 2000);
        var cut = await Assert.ThrowsAsync<ExtensionTestException>(() => host.RunJob(new Throwing(new InvalidOperationException(longText), true), host.JobContext("RefreshPremiumFlags")));
        Assert.Equal(1000, cut.Message.Length);
        Assert.Equal(("InvalidOperationException: " + longText)[..1000], cut.Message);
    }

    [Fact]
    public async Task A_misused_context_fails_the_job_with_the_usage_message()
    {
        var host = Host();
        var e = await Assert.ThrowsAsync<ExtensionTestException>(() => host.RunJob(new Throwing(new JobUsageException("x"), true), host.JobContext("RefreshPremiumFlags")));
        Assert.Equal("JobUsageException: x", e.Message);

        var read = host.JobContext("ReadOnlyReport");
        read.OnQuery(Active, Row(1, "A"));
        var ran = await Assert.ThrowsAsync<ExtensionTestException>(() => host.RunJob(new RefreshPremiumFlags(), read));
        Assert.Equal("JobUsageException: ReadOnlyReport may not run Catalogue.RefreshPremium; its contract lists no commands.", ran.Message.Replace("\r", ""));
    }

    [Fact]
    public void An_unknown_contract_name_lists_the_declared_contracts()
    {
        var host = Host();
        var e = Assert.Throws<ExtensionTestException>(() => host.JobContext("RefreshPremiumFlag"));
        Assert.Equal("The model declares no job contract 'RefreshPremiumFlag'. Did you mean 'RefreshPremiumFlags'? Declared job contracts: RefreshPremiumFlags, ReadOnlyReport.", e.Message);
        var other = Assert.Throws<ExtensionTestException>(() => host.JobContext("Nope"));
        Assert.EndsWith("Declared job contracts: RefreshPremiumFlags, ReadOnlyReport.", other.Message);
    }

    [Fact]
    public void A_model_without_jobs_has_no_job_contracts()
    {
        var host = ExtensionTestHost.Load(Path.Combine(Root, "tests", "Karu.Extensions.Testing.Tests", "fixtures", "ports"),
            typeof(Karu.Metamodel.AppModel).Assembly);
        Assert.Equal("The model declares no job contract 'RefreshPremiumFlags'. Declared job contracts: none.",
            Assert.Throws<ExtensionTestException>(() => host.JobContext("RefreshPremiumFlags")).Message);
    }

    // ---- 9.3 the README example

    [Fact]
    public async Task Readme_example_compiles_and_runs()
    {
        var host = Host();
        var context = host.JobContext("RefreshPremiumFlags");
        context.Clock = new DateTime(2026, 3, 1, 2, 0, 0, DateTimeKind.Utc);
        context.OnQuery("Catalogue.ActiveProducts",
            new Dictionary<string, object?> { ["id"] = 7L, ["sku"] = "TV-55" },
            new Dictionary<string, object?> { ["id"] = 8L, ["sku"] = "TV-65" });
        context.OnRun("Catalogue.RefreshPremium", (id, input) => id == 8
            ? new JobCommandResult(JobCommandStatus.Invalid, [new JobFieldError(null, "rule", "Not available.")])
            : JobCommandResult.Success());

        var e = await Assert.ThrowsAsync<ExtensionTestException>(() => host.RunJob(new RefreshPremiumFlags(), context));
        Assert.Equal("InvalidOperationException: TV-65: invalid", e.Message);
        Assert.Equal([(Refresh, 7L), (Refresh, 8L)], context.Calls.Select(c => (c.Command, c.Id)));
    }

    [Fact]
    public void Readme_documents_the_helpers_and_its_example_is_in_this_file()
    {
        var readme = File.ReadAllText(Path.Combine(Root, "src", "Karu.Extensions.Sdk", "README.md"));
        var start = readme.IndexOf("### Testing a job", StringComparison.Ordinal);
        var section = readme[start..readme.IndexOf("\n## ", start, StringComparison.Ordinal)];
        foreach (var phrase in new[] { "JobContext(contract)", "FakeJobContext", "RunJob(job, context)", "OnQuery", "OnRun", "Calls", "Clock", "Cancellation", "ExtensionTestException", "1000" })
            Assert.Contains(phrase, section);
        var source = File.ReadAllText(Path.Combine(Root, "tests", "Karu.Extensions.Testing.Tests", "JobHelperTests.cs"));
        var from = section.IndexOf("var host = ", StringComparison.Ordinal);
        var block = section[from..section.IndexOf("```", from, StringComparison.Ordinal)];
        foreach (var line in block.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("//") && !l.StartsWith("var host = ExtensionTestHost.Load")))
            Assert.Contains(line.Split("   //")[0].Trim(), source);
    }
}
