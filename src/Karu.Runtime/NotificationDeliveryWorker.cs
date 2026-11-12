using Karu.Data.Notifications;
using Karu.Data.Records;
using Karu.Metamodel;
using Karu.Metamodel.Ui;
using Karu.Ui;

namespace Karu.Runtime;

/// <summary>
/// Delivers Pending notifications after commit (add-notifications design D10): runs <see cref="DeliveryRunner"/>, then waits for
/// <see cref="Wake"/> (called right after a committing write) or the poll interval, and stops with the host. A run also happens at
/// start, so Pending rows resume after a restart. The business response never waits for it.
/// </summary>
public sealed class NotificationDeliveryWorker : BackgroundService, INotificationSignal
{
    /// <summary>The longest wait between two runs without a wake.</summary>
    public static readonly TimeSpan DefaultPollInterval = TimeSpan.FromSeconds(5);

    private readonly DeliveryRunner _runner;
    private readonly ILogger _logger;
    private readonly TimeSpan _poll;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _wake = new(0, 1);

    public NotificationDeliveryWorker(DeliveryRunner runner, ILogger logger, TimeSpan? pollInterval = null, TimeProvider? time = null)
    {
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _poll = pollInterval ?? DefaultPollInterval;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Asks for a run soon. Never throws (callers invoke it unguarded right after a successful commit) and is cheap:
    /// calls while a wake is already pending, after the host stopped, or after dispose do nothing.</summary>
    public void Wake()
    {
        try
        {
            if (_wake.CurrentCount == 0) _wake.Release();
        }
        catch (Exception)
        {
            // SemaphoreFullException (two callers raced to signal) or ObjectDisposedException: the wake is already pending or moot.
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var more = false;
            try
            {
                var summary = await _runner.RunOnceAsync(_time.GetUtcNow().UtcDateTime, stoppingToken).ConfigureAwait(false);
                more = summary.Handled >= DeliveryRunner.BatchSize; // a full batch: more may be due, no wait
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception error)
            {
                _logger.LogError(error, "Notification delivery run failed; trying again at the next wake or poll.");
            }
            if (more) continue;
            try { await _wake.WaitAsync(_poll, stoppingToken).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>The record link of a delivery: <c>/</c> + the route of the entity's detail page in the unrestricted effective UI with
    /// <c>:id</c> replaced (for example <c>/catalogue/product/7</c>); null when the entity is unknown or has no detail page.</summary>
    public static Func<string, long, string?> LinkBuilder(AppModel model, UiOverrides ui)
    {
        var details = EffectiveUi.Compute(model, ui, Caller.Unrestricted).Pages
            .Where(p => p.Template == "detail" && p.Entity is not null)
            .GroupBy(p => p.Entity!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.FirstOrDefault(p => p.IsDefault) ?? g.First(), StringComparer.Ordinal);
        return (qualified, id) =>
        {
            if (model.FindEntity(qualified) is not { } entity) return null;
            return details.TryGetValue($"{entity.Feature}/{entity.Name}", out var page)
                ? "/" + page.Route.Replace(":id", id.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)
                : null;
        };
    }
}
