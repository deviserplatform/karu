using Karu.Extensions.Sdk;

namespace Karu.Extensions.Testing.Tests;

/// <summary>The fakes and the host take and record <see cref="RecordKey"/>s (add-record-keys task 7.3, design D13), with the
/// <c>long</c> members next to them that the sample extension tests use.</summary>
public class RecordKeyHelperTests
{
    static readonly Guid Shipper = Guid.Parse("0b6c1d52-3f0e-4a8e-9c3a-5a1f0c2d7e11");

    static readonly string Root = FindRepoRoot();

    static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Karu.slnx"))) return dir.FullName;
        throw new InvalidOperationException($"No Karu.slnx above {AppContext.BaseDirectory}");
    }

    static ExtensionTestHost StockHost() => ExtensionTestHost.Load(
        Path.Combine(Root, "tests", "Karu.Extensions.Testing.Tests", "fixtures", "handler-data"), typeof(Karu.Metamodel.AppModel).Assembly);

    static ExtensionTestHost JobsHost() => ExtensionTestHost.Load(
        Path.Combine(Root, "tests", "Karu.Extensions.Testing.Tests", "fixtures", "jobs"), typeof(Karu.Metamodel.AppModel).Assembly);

    static ExtensionTestHost HandlersHost() => ExtensionTestHost.Load(
        Path.Combine(Root, "tests", "Karu.Extensions.Tests", "fixtures", "handlers"), typeof(Handlers.Extensions.ApplyPriceChange).Assembly);

    // ---- FakeHandlerData

    [Fact]
    public void Fake_handler_data_Run_takes_and_records_keys_of_every_type()
    {
        var data = StockHost().Data("Stock.Restock");
        data.Run("Count", 7);
        data.Run("Count", 8L);
        data.Run("Count", RecordKey.Of(9));
        data.Run("Stock.Count", RecordKey.Of("EU/WEST"));
        data.Run("Count", RecordKey.Of(Shipper), new Dictionary<string, object?> { ["quantity"] = 4 });

        Assert.Equal(
            [RecordKey.Of(7), RecordKey.Of(8), RecordKey.Of(9), RecordKey.Of("EU/WEST"), RecordKey.Of(Shipper)],
            data.KeyCalls.Select(c => c.Key));
        Assert.All(data.KeyCalls, c => Assert.Equal("Stock.Count", c.Command));
        Assert.Equal(4, data.KeyCalls[4].Input["quantity"]);
        // The long members of the old shape keep the integer-keyed calls.
        Assert.Equal([("Stock.Count", 7L), ("Stock.Count", 8L), ("Stock.Count", 9L)], data.Calls.Select(c => (c.Command, c.Id)));
    }

    [Fact]
    public void Fake_handler_data_Create_answers_and_records_keys()
    {
        var data = StockHost().Data("Stock.Restock");
        var first = data.Create("Movement", new Dictionary<string, object?>());
        long second = data.Create("Stock.Movement", new Dictionary<string, object?>()); // still a long for an integer key
        Assert.Equal((RecordKey.Of(1), 2L), (first, second));

        data.OnCreate("Movement", _ => RecordKey.Of("MV/7"));
        Assert.Equal(RecordKey.Of("MV/7"), data.Create("Movement", new Dictionary<string, object?>()));
        data.OnCreate("Movement", _ => Shipper == default ? 1 : RecordKey.Of(Shipper));
        Assert.Equal(RecordKey.Of(Shipper), data.Create("Movement", new Dictionary<string, object?>()));
        data.OnCreate("Movement", _ => 77);
        Assert.Equal(RecordKey.Of(77), data.Create("Movement", new Dictionary<string, object?>()));
        Assert.Equal([RecordKey.Of(1), RecordKey.Of(2), RecordKey.Of("MV/7"), RecordKey.Of(Shipper), RecordKey.Of(77)], data.CreatedKeys);
        Assert.Equal(5, data.Creates.Count);
    }

    [Fact]
    public void Fake_handler_data_OnRun_answers_by_id_or_by_key()
    {
        var data = StockHost().Data("Stock.Restock");
        var byId = new List<long>();
        var byKey = new List<RecordKey>();
        data.OnRun("Count", (id, _) => byId.Add(id));
        data.Run("Count", 7);
        Assert.Equal([7L], byId);
        data.OnRunKey("Count", (key, _) => byKey.Add(key));
        data.Run("Count", RecordKey.Of("EU/WEST"));
        data.Run("Count", 8);
        Assert.Equal([RecordKey.Of("EU/WEST"), RecordKey.Of(8)], byKey);
        Assert.Equal([7L], byId);
    }

    [Fact]
    public void Fake_handler_data_refuses_an_undeclared_command_for_a_key_too()
    {
        var data = StockHost().Data("Stock.Peek");
        var e = Assert.Throws<HandlerDataException>(() => data.Run("Count", RecordKey.Of(Shipper)));
        Assert.Equal("Undeclared data capability 'Stock.Count'.", e.Message);
        Assert.Empty(data.KeyCalls);
    }

    // ---- FakeJobContext

    [Fact]
    public void Fake_job_context_records_keys_and_keeps_the_long_calls()
    {
        var context = JobsHost().JobContext("RefreshPremiumFlags");
        Assert.True(context.Run("Catalogue.RefreshPremium", 7).Ok);
        Assert.True(context.Run("Catalogue.RefreshPremium", RecordKey.Of(8)).Ok);
        Assert.True(context.Run("Catalogue.RefreshPremium", RecordKey.Of("EU/WEST")).Ok);
        Assert.True(context.Run("Catalogue.RefreshPremium", RecordKey.Of(Shipper)).Ok);

        Assert.Equal([RecordKey.Of(7), RecordKey.Of(8), RecordKey.Of("EU/WEST"), RecordKey.Of(Shipper)], context.KeyCalls.Select(c => c.Key));
        Assert.Equal([7L, 8L], context.Calls.Select(c => c.Id));
    }

    [Fact]
    public void Fake_job_context_answers_by_key_and_pages_rows_with_any_key()
    {
        var context = JobsHost().JobContext("RefreshPremiumFlags");
        var refusal = new JobCommandResult(JobCommandStatus.Invalid, [new JobFieldError("price", "min", "Too low.")]);
        context.OnRunKey("Catalogue.RefreshPremium", (key, _) => key == RecordKey.Of("EU/WEST") ? refusal : JobCommandResult.Success());
        Assert.True(context.Run("Catalogue.RefreshPremium", 7).Ok);
        Assert.False(context.Run("Catalogue.RefreshPremium", RecordKey.Of("EU/WEST")).Ok);

        context.OnQuery("Catalogue.ActiveProducts",
            new Dictionary<string, object?> { ["id"] = RecordKey.Of("EU/WEST"), ["sku"] = "A" },
            new Dictionary<string, object?> { ["id"] = Shipper, ["sku"] = "B" },
            new Dictionary<string, object?> { ["id"] = 9, ["sku"] = "C" },
            new Dictionary<string, object?> { ["sku"] = "D" });
        var rows = context.Query("Catalogue.ActiveProducts").Rows;
        Assert.Equal([RecordKey.Of("EU/WEST"), RecordKey.Of(Shipper), RecordKey.Of(9), RecordKey.Of(4)], rows.Select(r => r.Key));
        Assert.Equal("EU/WEST", rows[0].Key.AsString());
        Assert.Equal(9L, rows[2].Id);
        Assert.Throws<InvalidOperationException>(() => rows[0].Id);
        Assert.Throws<ArgumentException>(() => context.OnQuery("Catalogue.ActiveProducts", new Dictionary<string, object?> { ["id"] = "x" }));
    }

    [Fact]
    public void Fake_job_context_OnRun_by_id_rejects_a_non_integer_key_loudly()
    {
        var context = JobsHost().JobContext("RefreshPremiumFlags");
        context.OnRun("Catalogue.RefreshPremium", (id, _) => JobCommandResult.Success());
        Assert.Throws<InvalidCastException>(() => context.Run("Catalogue.RefreshPremium", RecordKey.Of("EU/WEST")));
    }

    // ---- ExtensionTestHost

    [Fact]
    public void Host_builds_events_from_a_key_of_any_type()
    {
        var host = HandlersHost();
        var values = new Dictionary<string, object?> { ["sku"] = "TV-55", ["price"] = 110.00m, ["percent"] = 10m };

        var integer = host.Event("Catalogue.ProductRepriced", RecordKey.Of(7), values);
        Assert.Equal((RecordKey.Of(7), 7L, "Catalogue.Product"), (integer.SourceKey, integer.SourceId, integer.SourceEntity));

        var uuid = host.Event("Catalogue.ProductRepriced", RecordKey.Of(Shipper), values, sourceEntity: "Catalogue.Brand");
        Assert.Equal(RecordKey.Of(Shipper), uuid.SourceKey);
        Assert.Equal("Catalogue.Brand", uuid.SourceEntity);

        var text = host.Event("Catalogue.ProductRepriced", RecordKey.Of("EU/WEST"), values);
        Assert.Equal("EU/WEST", text.SourceKey.AsString());
        Assert.Equal("Catalogue.Product", text.SourceEntity);
        Assert.Contains("\"id\":\"EU/WEST\"", text.ToString());

        Assert.Equal(RecordKey.Of(7), host.Event("Catalogue.ProductRepriced", 7, values).SourceKey);
        Assert.Equal(RecordKey.Of(7), host.Event("Catalogue.ProductRepriced", sourceId: 7, values).SourceKey);
        var unknown = Assert.Throws<ExtensionTestException>(() => host.Event("Catalogue.ProductRepricd", RecordKey.Of("EU"), values));
        Assert.Contains("The model declares no event 'Catalogue.ProductRepricd'", unknown.Message);
        Assert.Throws<ExtensionTestException>(() => host.Event("Catalogue.ProductRepriced", RecordKey.Of("EU"), values, sourceEntity: "Catalogue.Brnd"));
        Assert.Throws<ExtensionTestException>(() => host.Event("Catalogue.ProductRepriced", 0, values));
    }

    [Fact]
    public void Host_dispatch_reads_a_key_write_back_as_a_RunWrite_with_a_key()
    {
        var host = HandlersHost();
        var e = host.Event("Catalogue.ProductRepriced", RecordKey.Of(7),
            new Dictionary<string, object?> { ["sku"] = "TV-55", ["price"] = 110.00m, ["percent"] = 10m });
        var outcome = host.Dispatch("Catalogue.RecordPriceChange", e);
        Assert.True(outcome.Valid);
        var create = Assert.IsType<CreateWrite>(Assert.Single(outcome.Writes));
        Assert.Equal(7L, create.Values["product"]);
    }
}
