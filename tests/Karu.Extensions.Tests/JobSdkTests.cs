using System.Text.Json;
using Karu.Extensions.Sdk;

namespace Karu.Extensions.Tests;

public class JobSdkTests
{
    // The README's job example, verbatim.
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

    sealed class HandContext(IReadOnlyList<JobRow> rows, Func<long, JobCommandResult>? answer = null) : JobContext
    {
        static readonly string[] Commands = ["Catalogue.RefreshPremium"];
        static readonly string[] Queries = ["Catalogue.ActiveProducts"];
        public List<(string Command, long Id, IReadOnlyDictionary<string, object?>? Input)> Calls { get; } = [];
        public override string Job => "NightlyPremiumRefresh";
        public override string Contract => "RefreshPremiumFlags";
        public override long RunId => 5;
        public override DateTime UtcNow => new(2026, 11, 13, 2, 0, 0, DateTimeKind.Utc);
        public override CancellationToken CancellationToken => CancellationToken.None;

        public override JobQueryPage Query(string query, int page = 1, int size = 100)
        {
            if (!Queries.Contains(query)) throw JobUsageException.Unlisted(Contract, JobNameKind.Query, query, Queries);
            CheckPaging(page, size);
            return new JobQueryPage(rows.Skip((page - 1) * size).Take(size).ToList(), rows.Count, page, size);
        }

        public override JobCommandResult Run(string command, long id, IReadOnlyDictionary<string, object?>? input = null)
        {
            if (!Commands.Contains(command)) throw JobUsageException.Unlisted(Contract, JobNameKind.Command, command, Commands);
            Calls.Add((command, id, input));
            return answer?.Invoke(id) ?? JobCommandResult.Success();
        }
    }

    static JobRow Product(long id, string sku) =>
        new(id, ("sku", sku), ("price", 1299.00m), ("brand.name", "Acme"));

    [Fact]
    public async Task Sample_job_visits_every_row_once_across_pages()
    {
        var rows = Enumerable.Range(1, 250).Select(i => Product(i, $"SKU{i}")).ToList();
        var context = new HandContext(rows);
        await new RefreshPremiumFlags().Run(context);
        Assert.Equal(Enumerable.Range(1, 250).Select(i => (long)i), context.Calls.Select(c => c.Id));
        Assert.All(context.Calls, c => Assert.Equal("Catalogue.RefreshPremium", c.Command));
    }

    [Fact]
    public async Task Refused_command_result_is_not_ok_and_carries_field_errors()
    {
        var error = new JobFieldError("price", "min", "Price must be at least 1.");
        var context = new HandContext([Product(9, "A-9")], _ => new JobCommandResult(JobCommandStatus.Invalid, [error]));
        var result = context.Run("Catalogue.RefreshPremium", 9);
        Assert.False(result.Ok);
        Assert.Equal("invalid", result.Status);
        Assert.Equal([error], result.Errors);
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => new RefreshPremiumFlags().Run(context));
        Assert.Equal("A-9: invalid", e.Message);
    }

    [Theory]
    [InlineData("ok", true)]
    [InlineData("invalid", false)]
    [InlineData("notAvailable", false)]
    [InlineData("notFound", false)]
    [InlineData("approvalUnavailable", false)]
    public void Ok_is_true_only_for_status_ok(string status, bool ok)
    {
        Assert.Equal(ok, new JobCommandResult(status, []).Ok);
        Assert.Empty(JobCommandResult.Success().Errors);
        Assert.True(JobCommandResult.Success().Ok);
        Assert.Equal(["ok", "invalid", "notAvailable", "notFound", "approvalUnavailable"],
            [JobCommandStatus.Ok, JobCommandStatus.Invalid, JobCommandStatus.NotAvailable, JobCommandStatus.NotFound, JobCommandStatus.ApprovalUnavailable]);
    }

    [Fact]
    public void Unlisted_names_name_the_listed_ones()
    {
        var context = new HandContext([]);
        Assert.Equal("RefreshPremiumFlags may not run Catalogue.PublishProduct; its contract lists the commands Catalogue.RefreshPremium.",
            Assert.Throws<JobUsageException>(() => context.Run("Catalogue.PublishProduct", 1)).Message);
        Assert.Equal("RefreshPremiumFlags may not read Catalogue.AllProducts; its contract lists the queries Catalogue.ActiveProducts.",
            Assert.Throws<JobUsageException>(() => context.Query("Catalogue.AllProducts")).Message);
    }

    [Fact]
    public void Unlisted_message_builder_covers_empty_and_several_names()
    {
        Assert.Equal("J may not run A.B; its contract lists no commands.",
            JobUsageException.Unlisted("J", JobNameKind.Command, "A.B", []).Message);
        Assert.Equal("J may not read A.B; its contract lists no queries.",
            JobUsageException.Unlisted("J", JobNameKind.Query, "A.B", []).Message);
        Assert.Equal("J may not run A.B; its contract lists the commands X.One, X.Two.",
            JobUsageException.Unlisted("J", JobNameKind.Command, "A.B", ["X.One", "X.Two"]).Message);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    [InlineData(-1)]
    public void Page_size_outside_1_to_100_is_a_usage_error(int size)
    {
        var context = new HandContext([]);
        Assert.Equal("Page size must be from 1 to 100.",
            Assert.Throws<JobUsageException>(() => context.Query("Catalogue.ActiveProducts", 1, size)).Message);
        Assert.Equal(1, context.Query("Catalogue.ActiveProducts", 1, 1).Size);
        Assert.Equal(100, context.Query("Catalogue.ActiveProducts", 1, 100).Size);
        Assert.Equal("Page must be 1 or more.",
            Assert.Throws<JobUsageException>(() => context.Query("Catalogue.ActiveProducts", 0, 10)).Message);
    }

    [Fact]
    public void Context_members_are_reachable()
    {
        JobContext context = new HandContext([]);
        Assert.Equal("NightlyPremiumRefresh", context.Job);
        Assert.Equal(5, context.RunId);
        Assert.Equal(DateTimeKind.Utc, context.UtcNow.Kind);
    }

    static JobRow FullRow() => new(42,
        ("price", 1299.00m), ("sku", "A-1"), ("brand.name", "Acme"), ("brand", 3L), ("stock", 7), ("active", true),
        ("since", new DateOnly(2026, 1, 31)), ("updated", new DateTime(2026, 11, 13, 1, 2, 3, 456, DateTimeKind.Utc)),
        ("note", null));

    [Fact]
    public void Query_row_values_are_typed_and_exact()
    {
        var row = FullRow();
        Assert.Equal(42, row.Id);
        Assert.Equal(["price", "sku", "brand.name", "brand", "stock", "active", "since", "updated", "note"], row.Paths);
        Assert.Equal(1299.00m, row.Get<decimal>("price"));
        Assert.Equal("1299.00", row.Get<decimal>("price").ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("Acme", row.Get<string>("brand.name"));
        Assert.Equal(3L, row.Get<long>("brand"));
        Assert.Equal(7, row.Get<int>("stock"));
        Assert.True(row.Get<bool>("active"));
        Assert.Equal(new DateOnly(2026, 1, 31), row.Get<DateOnly>("since"));
        var updated = row.Get<DateTime>("updated");
        Assert.Equal(DateTimeKind.Utc, updated.Kind);
        Assert.Equal(new DateTime(2026, 11, 13, 1, 2, 3, 456, DateTimeKind.Utc), updated);
        Assert.Equal(1299.00m, row.Get<decimal?>("price"));
        Assert.Null(row.Get<string>("note"));
        Assert.Null(row.Get<decimal?>("note"));
        Assert.True(row.IsNull("note"));
        Assert.Equal("A-1", row["sku"]);
    }

    [Fact]
    public void Times_become_utc()
    {
        var offset = new DateTimeOffset(2026, 11, 13, 3, 0, 0, TimeSpan.FromHours(1));
        var row = new JobRow(1, ("a", offset), ("b", new DateTime(2026, 11, 13, 2, 0, 0, DateTimeKind.Unspecified)));
        Assert.Equal(new DateTime(2026, 11, 13, 2, 0, 0, DateTimeKind.Utc), row.Get<DateTime>("a"));
        Assert.Equal(DateTimeKind.Utc, row.Get<DateTime>("b").Kind);
    }

    [Fact]
    public void Unknown_path_suggests_a_close_one()
    {
        var e = Assert.Throws<UnknownFieldException>(() => FullRow().Get<decimal>("prise"));
        Assert.Equal("Job row '42' has no field 'prise'. Did you mean 'price'? Known fields: price, sku, brand.name, brand, stock, active, since, updated, note.", e.Message);
        Assert.Equal("price", e.Suggestion);
        Assert.Throws<UnknownFieldException>(() => FullRow()["nope"]);
    }

    [Fact]
    public void Wrong_type_and_null_as_value_type_throw_field_type_exception()
    {
        var row = FullRow();
        var wrong = Assert.Throws<FieldTypeException>(() => row.Get<int>("price"));
        Assert.Equal("row 42.price is decimal; read it as Decimal, not as Int32.", wrong.Message);
        Assert.Equal("price", wrong.Field);
        var asString = Assert.Throws<FieldTypeException>(() => row.Get<string>("stock"));
        Assert.Contains("stock is int", asString.Message);
        var nul = Assert.Throws<FieldTypeException>(() => row.Get<decimal>("note"));
        Assert.Equal("row 42.note is null; read it as Decimal? instead.", nul.Message);
    }

    [Fact]
    public void Unsupported_value_types_and_duplicate_paths_are_rejected()
    {
        Assert.Throws<FieldTypeException>(() => new JobRow(1, ("x", 1.5)));
        Assert.Throws<FieldTypeException>(() => new JobRow(1, ("x", new RecordRef(1, "A"))));
        Assert.Throws<ArgumentException>(() => new JobRow(1, ("x", 1), ("x", 2)));
    }

    [Fact]
    public void Json_round_trip_keeps_values_types_and_order()
    {
        var row = FullRow();
        var json = row.ToJson();
        Assert.Equal(
            "{\"id\":42,\"values\":[{\"path\":\"price\",\"type\":\"decimal\",\"value\":1299.00},{\"path\":\"sku\",\"type\":\"string\",\"value\":\"A-1\"}," +
            "{\"path\":\"brand.name\",\"type\":\"string\",\"value\":\"Acme\"},{\"path\":\"brand\",\"type\":\"long\",\"value\":3}," +
            "{\"path\":\"stock\",\"type\":\"int\",\"value\":7},{\"path\":\"active\",\"type\":\"bool\",\"value\":true}," +
            "{\"path\":\"since\",\"type\":\"date\",\"value\":\"2026-01-31\"},{\"path\":\"updated\",\"type\":\"datetime\",\"value\":\"2026-11-13T01:02:03.456Z\"}," +
            "{\"path\":\"note\",\"value\":null}]}",
            json.GetRawText());
        var back = JobRow.FromJson(json);
        Assert.Equal(row.Id, back.Id);
        Assert.Equal(row.Paths, back.Paths);
        foreach (var p in row.Paths) Assert.Equal(row[p], back[p]);
        Assert.Equal("1299.00", back.Get<decimal>("price").ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(DateTimeKind.Utc, back.Get<DateTime>("updated").Kind);
        Assert.Equal(json.GetRawText(), back.ToJson().GetRawText());
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("{\"values\":[]}")]
    [InlineData("{\"id\":1}")]
    [InlineData("{\"id\":1,\"values\":[],\"x\":1}")]
    [InlineData("{\"id\":1,\"values\":[{\"path\":\"a\",\"type\":\"int\",\"value\":\"x\"}]}")]
    [InlineData("{\"id\":1,\"values\":[{\"path\":\"a\",\"type\":\"money\",\"value\":1}]}")]
    [InlineData("{\"id\":1,\"values\":[{\"path\":\"a\",\"value\":1}]}")]
    [InlineData("{\"id\":1,\"values\":[{\"path\":\"a\",\"type\":\"int\",\"value\":null}]}")]
    [InlineData("{\"id\":1,\"values\":[{\"path\":\"a\",\"type\":\"int\",\"value\":1},{\"path\":\"a\",\"type\":\"int\",\"value\":2}]}")]
    public void Malformed_json_throws_wire_format_exception(string text)
    {
        using var doc = JsonDocument.Parse(text);
        Assert.Throws<WireFormatException>(() => JobRow.FromJson(doc.RootElement));
    }

    [Fact]
    public void Row_without_values_round_trips()
    {
        var row = new JobRow(3);
        Assert.Equal("{\"id\":3,\"values\":[]}", row.ToJson().GetRawText());
        Assert.Empty(JobRow.FromJson(row.ToJson()).Paths);
    }

    [Fact]
    public void Readme_states_the_job_rules_and_holds_the_example()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) dir = dir.Parent;
        var readme = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Karu.Extensions.Sdk", "README.md"));
        var start = readme.IndexOf("## Jobs", StringComparison.Ordinal);
        var end = readme.IndexOf("\n## ", start + 1, StringComparison.Ordinal);
        var jobs = readme[start..end];
        foreach (var phrase in new[] { "Listed names only", "System", "one transaction", "UTC", "seconds field", "no catch-up", "public class RefreshPremiumFlags".Replace("public class", "public sealed class") })
            Assert.Contains(phrase, jobs, StringComparison.OrdinalIgnoreCase);
        // the example in the README is this file's RefreshPremiumFlags, line for line
        var source = File.ReadAllText(Path.Combine(dir.FullName, "tests", "Karu.Extensions.Tests", "JobSdkTests.cs"));
        var from = jobs.IndexOf("public sealed class RefreshPremiumFlags", StringComparison.Ordinal);
        var block = jobs[from..jobs.IndexOf("```", from, StringComparison.Ordinal)];
        foreach (var line in block.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0))
            Assert.Contains(line, source);
    }
}
