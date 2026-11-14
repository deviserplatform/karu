using Karu.Data.Jobs;
using Karu.Extensions.Sdk;
using Karu.Metamodel.Infra;
using Xunit;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>Scheduled jobs "Job context runs only listed names" and "Row filter applies to System" (group 8, task 8.1). The
/// PostgreSQL project holds a copy of these tests; keep the two in step.</summary>
public sealed class JobContextTests
{
    [PostgresFact]
    public void Listed_query_and_command_read_two_active_products_and_refresh_both()
    {
        using var f = new JobFixture();
        var first = f.Seed("A-1", "Lamp");
        var second = f.Seed("A-2", "Desk");
        f.Seed("D-1", "Draft one", status: "Draft");
        var context = f.Context(runId: 42);

        var page = context.Query("Catalogue.ActiveProducts");
        Assert.Equal(2, page.Total);
        Assert.Equal([1, 100, 2], [page.Page, page.Size, page.Rows.Count]);
        Assert.Equal([first, second], page.Rows.Select(r => r.Id));
        Assert.Equal(["sku", "name", "price", "stock", "status"], page.Rows[0].Paths);
        Assert.Equal("A-1", page.Rows[0].Get<string>("sku"));
        Assert.Equal("Active", page.Rows[0].Get<string>("status"));
        Assert.Equal(1, page.Rows[0].Get<int>("stock"));
        Assert.Equal(9.5m, page.Rows[0].Get<decimal>("price"));

        foreach (var row in page.Rows)
            { var r = context.Run("Catalogue.Refresh", row.Id); Assert.True(r.Ok, r.Status + ": " + string.Join("; ", r.Errors)); }
        Assert.Equal(f.Clock.UtcNow, f.Business(first).RefreshedAt);
        Assert.Equal(f.Clock.UtcNow, f.Business(second).RefreshedAt);
        Assert.Equal(["NightlyRefresh", "RefreshFlags", "42"], [context.Job, context.Contract, context.RunId.ToString()]);
        Assert.Equal(f.Clock.UtcNow, context.UtcNow);
        Assert.Equal(DateTimeKind.Utc, context.UtcNow.Kind);
    }

    [PostgresFact]
    public void An_unlisted_command_throws_the_contract_message_and_nothing_is_read_or_written()
    {
        using var f = new JobFixture();
        var id = f.Seed("A-1", "Lamp", status: "Draft");
        var before = (f.Count("karu_audit_entry"), f.Count("catalogue_product"), f.Count("karu_approval_request"));
        var invocations = f.Invocations.Count;

        var error = Assert.Throws<JobUsageException>(() => f.Context().Run("Catalogue.Finish", id,
            new Dictionary<string, object?> { ["reason"] = "go" }));
        Assert.Equal("RefreshFlags may not run Catalogue.Finish; its contract lists the commands Catalogue.Refresh, Catalogue.SetStock.", error.Message);
        Assert.Equal(invocations, f.Invocations.Count); // no row filter, rule or handler ran either
        Assert.Equal(before, (f.Count("karu_audit_entry"), f.Count("catalogue_product"), f.Count("karu_approval_request")));
        Assert.Equal(("Draft", "Lamp"), (f.Business(id).Status, f.Business(id).Name));

        var none = new JobContractDef("Quiet", ["Catalogue.ActiveProducts"], []);
        Assert.Equal("Quiet may not run Catalogue.Refresh; its contract lists no commands.",
            Assert.Throws<JobUsageException>(() => f.Context(none).Run("Catalogue.Refresh", id)).Message);
    }

    [PostgresFact]
    public void An_unlisted_query_throws_before_anything_is_read()
    {
        using var f = new JobFixture();
        f.Seed("A-1", "Lamp");
        var invocations = f.Invocations.Count;
        var error = Assert.Throws<JobUsageException>(() => f.Context().Query("Catalogue.AllProducts"));
        Assert.Equal("RefreshFlags may not read Catalogue.AllProducts; its contract lists the queries Catalogue.ActiveProducts.", error.Message);
        Assert.Equal(invocations, f.Invocations.Count);

        var none = new JobContractDef("Writer", [], ["Catalogue.Refresh"]);
        Assert.Equal("Writer may not read Catalogue.ActiveProducts; its contract lists no queries.",
            Assert.Throws<JobUsageException>(() => f.Context(none).Query("Catalogue.ActiveProducts")).Message);
    }

    [PostgresFact]
    public void The_row_filter_applies_to_System_so_no_Draft_product_is_returned()
    {
        using var f = new JobFixture();
        f.Seed("A-1", "Lamp");
        f.Seed("D-1", "Draft one", status: "Draft");
        f.Seed("A-2", "Desk");
        var page = f.Context(f.EnterContractWithAll()).Query("Catalogue.AllProducts");
        Assert.Equal(["A-1", "A-2"], page.Rows.Select(r => r.Get<string>("sku")));
        Assert.Equal(2, page.Total); // the total is narrowed too
        Assert.All(page.Rows, r => Assert.Equal("Active", r.Get<string>("status")));
        Assert.True(page.Rows[0].IsNull("refreshedAt"));
        Assert.Contains("Catalogue.ProductsForRole", f.Invocations);
    }

    [PostgresFact]
    public void A_record_the_row_filter_hides_answers_notFound_to_a_job_command_and_nothing_is_written()
    {
        using var f = new JobFixture();
        var hidden = f.Seed("D-1", "Draft one", status: "Draft");
        var audit = f.Count("karu_audit_entry");
        var result = f.Context().Run("Catalogue.Refresh", hidden);
        Assert.Equal(JobCommandStatus.NotFound, result.Status);
        Assert.False(result.Ok);
        Assert.Equal("notFound", result.Errors.Single().Code);
        Assert.Null(f.Business(hidden).RefreshedAt);
        Assert.Equal(audit, f.Count("karu_audit_entry"));
        Assert.Equal(JobCommandStatus.NotFound, f.Context().Run("Catalogue.Refresh", 9999).Status);
    }

    [PostgresFact]
    public void Page_and_size_limits_throw_and_paging_walks_the_rows()
    {
        using var f = new JobFixture();
        foreach (var n in Enumerable.Range(1, 3)) f.Seed($"A-{n}", $"P{n}");
        var context = f.Context();
        Assert.Equal(JobUsageException.PageSizeMessage, Assert.Throws<JobUsageException>(() => context.Query("Catalogue.ActiveProducts", 1, 0)).Message);
        Assert.Equal("Page size must be from 1 to 100.", Assert.Throws<JobUsageException>(() => context.Query("Catalogue.ActiveProducts", 1, 101)).Message);
        Assert.Equal(JobUsageException.PageMessage, Assert.Throws<JobUsageException>(() => context.Query("Catalogue.ActiveProducts", 0, 10)).Message);
        Assert.Equal(100, context.Query("Catalogue.ActiveProducts", 1, 100).Size);

        var one = context.Query("Catalogue.ActiveProducts", 1, 2);
        var two = context.Query("Catalogue.ActiveProducts", 2, 2);
        Assert.Equal(["A-1", "A-2"], one.Rows.Select(r => r.Get<string>("sku")));
        Assert.Equal(["A-3"], two.Rows.Select(r => r.Get<string>("sku")));
        Assert.Equal([3, 3], [one.Total, two.Total]);
        Assert.Empty(context.Query("Catalogue.ActiveProducts", 3, 2).Rows);
    }

    [PostgresFact]
    public void Input_is_converted_with_the_command_input_fields_and_errors_come_back_as_invalid()
    {
        using var f = new JobFixture();
        var id = f.Seed("A-1", "Lamp", stock: 1);
        var context = f.Context();

        Assert.True(context.Run("Catalogue.SetStock", id, new Dictionary<string, object?> { ["stock"] = 7 }).Ok);
        Assert.Equal(7, f.Business(id).Stock);

        var wrongType = context.Run("Catalogue.SetStock", id, new Dictionary<string, object?> { ["stock"] = "many" });
        Assert.Equal(JobCommandStatus.Invalid, wrongType.Status);
        Assert.Equal("stock", wrongType.Errors.Single().Field);
        var missing = context.Run("Catalogue.SetStock", id);
        Assert.Equal(JobCommandStatus.Invalid, missing.Status);
        Assert.Equal("stock", missing.Errors.Single().Field);
        Assert.Equal(7, f.Business(id).Stock); // refused calls changed nothing
    }

    [PostgresFact]
    public void RunForJob_refuses_a_command_that_is_not_a_custom_System_command()
    {
        using var f = new JobFixture();
        var id = f.Seed("A-1", "Lamp");
        var error = Assert.Throws<InvalidOperationException>(() => f.Commands.RunForJob(f.Command("Rename"), id, default, "NightlyRefresh"));
        Assert.Contains("Rename", error.Message);
        Assert.Equal("Lamp", f.Business(id).Name);
    }
}
