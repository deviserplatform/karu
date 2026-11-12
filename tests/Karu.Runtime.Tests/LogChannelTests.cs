using System.Net;
using Karu.Data.Notifications;
using Microsoft.Extensions.Logging;

namespace Karu.Runtime.Tests;

/// <summary>Task 9.3: the built-in LogChannel (add-notifications design D10, spec "Development log" and "Production start").</summary>
public sealed class LogChannelTests
{
    private const string LogBinding = "  log:     { adapter: LogChannel }\n";

    private sealed class Capture : ILoggerProvider
    {
        public List<(string Category, LogLevel Level, string Message)> Entries { get; } = [];
        public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);
        public void Dispose() { }

        private sealed class Logger(Capture owner, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                lock (owner.Entries) owner.Entries.Add((category, logLevel, formatter(state, exception)));
            }
        }

        public List<(string Category, LogLevel Level, string Message)> Snapshot() { lock (Entries) return [.. Entries]; }
    }

    [Fact]
    public async Task Development_writes_one_information_line_per_delivery_and_marks_it_sent()
    {
        using var f = new ChannelsFixture("inApp, log", LogBinding);
        var logs = new Capture();
        await using var app = f.Build(logs); await app.StartAsync();
        var manager = await ChannelsFixture.SignedIn(app, "manager.dev");

        Assert.Equal(HttpStatusCode.Created, (await ChannelsFixture.CreateProduct(manager, "LG-1")).Status);

        await ChannelsFixture.Until(() => f.Delivery("log")?.Status == DeliveryStatus.Sent, "the log delivery");
        var id = f.NotificationIds().Single();
        var line = Assert.Single(logs.Snapshot(), e => e.Category == "Karu.Notifications");
        Assert.Equal(LogLevel.Information, line.Level);
        Assert.Equal($"Notification {id} Catalogue.ProductAwaitsApproval to dev:manager.dev: Product LG-1 (Lamp) awaits your approval", line.Message);
        Assert.Equal(1, f.Delivery("log")!.Attempts);
    }

    private static RuntimeStartupException Refused(string model, params string[] args)
    {
        using var env = TestSupport.SetEnv(("KARU_MODEL_COMMIT", "test"), ("ASPNETCORE_ENVIRONMENT", null), ("DOTNET_ENVIRONMENT", null));
        return Assert.Throws<RuntimeStartupException>(() => RuntimeHost.Build(new RuntimeOptions(model), args));
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData(null)] // no --environment: Production
    public void A_start_outside_Development_with_a_LogChannel_is_refused_with_exit_2(string? environment)
    {
        using var f = new ChannelsFixture("inApp, log", LogBinding, ChannelsFixture.Plain);
        var ex = Refused(f.Root, environment is null ? [] : ["--environment", environment]);
        Assert.Equal(2, ex.ExitCode);
        Assert.Equal("LogChannel writes message texts to the log and runs only in Development; remove it from infra/notifications.yaml.", Assert.Single(ex.Messages));
        Assert.Equal(LogChannel.RefusedMessage, ex.Messages.Single());
    }

    [Fact]
    public async Task The_same_model_starts_in_Development()
    {
        using var f = new ChannelsFixture("inApp, log", LogBinding);
        await using var app = f.Build();
        Assert.NotNull(app);
    }

    [Fact]
    public async Task A_model_without_a_LogChannel_starts_in_Production_as_before()
    {
        using var f = new ChannelsFixture("inApp", fixture: ChannelsFixture.Plain);
        using var env = TestSupport.SetEnv(("KARU_MODEL_COMMIT", "test"), ("ASPNETCORE_ENVIRONMENT", null), ("DOTNET_ENVIRONMENT", null));
        await using var app = RuntimeHost.Build(new RuntimeOptions(f.Root), ["--environment", "Production"], b => b.ClearProviders());
        Assert.NotNull(app);

        var plain = TestSupport.CopyFixture("catalogue-ui");
        TestSupport.Migrate(plain);
        await using var other = RuntimeHost.Build(new RuntimeOptions(plain), ["--environment", "Production"], b => b.ClearProviders());
        Assert.NotNull(other);
    }
}
