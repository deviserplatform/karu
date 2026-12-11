using System.Data.Common;
using Karu.Data.Dialect;
using Karu.Extensions;
using Karu.Extensions.Sdk;
using Karu.Metamodel.Infra;

namespace Karu.Data.Notifications;

/// <summary>What one <see cref="DeliveryRunner.RunOnceAsync"/> did: rows sent, kept Pending for a later attempt, marked Failed (a
/// final failure or an unbound channel), and rows skipped because another worker claimed them first.</summary>
public sealed record DeliveryRunSummary(int Sent, int Retried, int Failed, int Skipped)
{
    /// <summary>Rows that reached an outcome in this run.</summary>
    public int Handled => Sent + Retried + Failed;
}

/// <summary>
/// Sends the due Pending deliveries (add-notifications design D10). For each due row: claim it in its own short transaction (a
/// guarded UPDATE, so of two workers exactly one wins), send outside any transaction through <see cref="ChannelInvoker"/>, then
/// record the outcome in another short transaction: <c>Sent</c>, a retry after 30 s / 2 min / 10 min / 1 h, or <c>Failed</c> when the
/// fifth attempt failed. A crash between the send and the outcome leaves the row leased; it is sent again once the 5 min lease
/// ends (at-least-once). A row whose channel is not bound is <c>Failed</c> without a claim and without calling an adapter.
/// </summary>
/// <remarks>
/// Every database write here is a plain transaction (never the database-wide advisory write gate of
/// <see cref="IDialectProvider.BeginWriteTransaction"/>): a delivery write touches only its own platform row, contends with nothing
/// that gate protects, and must not wait for or time out behind a running business write. Safety between workers comes from the
/// guarded UPDATEs of <see cref="DeliveryStore"/>.
/// </remarks>
public sealed class DeliveryRunner
{
    /// <summary>The most due rows one run reads.</summary>
    public const int BatchSize = 50;

    /// <summary>The lease a claim takes: a claimed row is not due again before it ends.</summary>
    public static readonly TimeSpan Lease = TimeSpan.FromMinutes(5);

    /// <summary>The sends allowed before a row is marked Failed.</summary>
    public const int MaxAttempts = 5;

    /// <summary>The wait after the n-th failed attempt (index n - 1).</summary>
    public static IReadOnlyList<TimeSpan> Backoff { get; } =
        Array.AsReadOnly([TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10), TimeSpan.FromHours(1)]);

    /// <summary>The longest subject: the text cut to this many characters, the last one an ellipsis when it was cut.</summary>
    public const int SubjectLength = 120;

    private readonly IDialectProvider _provider;
    private readonly NotificationBindingDef _binding;
    private readonly IReadOnlyDictionary<string, INotificationChannel> _channels;
    private readonly Func<string, RecordKey, string?> _link;
    private readonly TimeSpan _timeout;
    private readonly TimeSpan _lease;
    private readonly Action<long, Exception>? _onError;
    private readonly DeliveryStore _store;

    /// <param name="provider">The platform database.</param>
    /// <param name="binding">The running model's channel binding; a channel it does not declare is unbound.</param>
    /// <param name="channels">Adapter instances by channel name (extension adapters and <c>LogChannel</c>; the in-app channel has
    /// no send and needs none). A declared channel without an instance is treated as unbound.</param>
    /// <param name="link">The app-relative route of a record (entity qualified name, record key), or null when it has none.</param>
    /// <param name="sendTimeout">The send timeout; null is <see cref="ChannelInvoker.DefaultTimeout"/> (30 s). Tests pass their own.</param>
    /// <param name="lease">The claim lease; null is <see cref="Lease"/> (5 min). Tests pass their own.</param>
    /// <param name="onError">Told of a delivery id and the unexpected (database) error that stopped it; the run goes on with the next row.</param>
    public DeliveryRunner(IDialectProvider provider, NotificationBindingDef binding, IReadOnlyDictionary<string, INotificationChannel> channels,
        Func<string, RecordKey, string?> link, TimeSpan? sendTimeout = null, TimeSpan? lease = null, Action<long, Exception>? onError = null)
    {
        _provider = provider ?? throw new ArgumentNullException(nameof(provider));
        _binding = binding ?? throw new ArgumentNullException(nameof(binding));
        _channels = channels ?? throw new ArgumentNullException(nameof(channels));
        _link = link ?? throw new ArgumentNullException(nameof(link));
        _timeout = sendTimeout ?? ChannelInvoker.DefaultTimeout;
        _lease = lease ?? Lease;
        _onError = onError;
        _store = new DeliveryStore(provider);
    }

    /// <summary>The wording of a row whose channel is no longer bound.</summary>
    public static string UnboundMessage(string channel) => $"Channel '{channel}' is not bound in infra/notifications.yaml.";

    /// <summary>The subject of a message: <paramref name="text"/> itself, or its first characters plus an ellipsis, 120 in all.</summary>
    public static string SubjectOf(string text)
    {
        if (text.Length <= SubjectLength) return text;
        var keep = SubjectLength - 1;
        if (char.IsHighSurrogate(text[keep - 1])) keep--; // never split a surrogate pair
        return text[..keep] + "…";
    }

    /// <summary>Sends every Pending delivery due at <paramref name="now"/> (UTC), oldest first, up to <see cref="BatchSize"/> rows.
    /// All times written (claim, lease, backoff, <c>sent_at</c>) derive from <paramref name="now"/>.</summary>
    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled (a claimed row stays leased).</exception>
    public async Task<DeliveryRunSummary> RunOnceAsync(DateTime now, CancellationToken cancellationToken = default)
    {
        if (now.Kind != DateTimeKind.Utc) throw new ArgumentException("The time must be UTC.", nameof(now));
        IReadOnlyList<DeliveryRow> due = InTransaction(false, (c, t) => _store.Due(c, t, now, BatchSize));
        int sent = 0, retried = 0, failed = 0, skipped = 0;
        foreach (var row in due)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                switch (await Deliver(row, now, cancellationToken).ConfigureAwait(false))
                {
                    case Outcome.Sent: sent++; break;
                    case Outcome.Retried: retried++; break;
                    case Outcome.Failed: failed++; break;
                    default: skipped++; break;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception error)
            {
                // One broken row (a database error) must not stop the others; a claimed row is leased and tried again after the lease.
                _onError?.Invoke(row.Id, error);
                skipped++;
            }
        }
        return new DeliveryRunSummary(sent, retried, failed, skipped);
    }

    private enum Outcome { Skipped, Sent, Retried, Failed }

    private async Task<Outcome> Deliver(DeliveryRow row, DateTime now, CancellationToken cancellationToken)
    {
        var bound = _binding.Find(row.Channel);
        if (bound is null) return Unbound(row);
        if (bound.Adapter == NotificationBindingDef.InAppAdapter)
        {
            // The in-app channel has no send: its rows are Sent at insert. A Pending one (never written by the platform) is settled.
            return InTransaction(true, (c, t) => _store.MarkSent(c, t, row.Id, now)) ? Outcome.Sent : Outcome.Skipped;
        }
        if (!_channels.TryGetValue(row.Channel, out var channel)) return Unbound(row);

        // Claim and read the message in one short transaction; the send itself runs outside any transaction.
        var details = InTransaction(true, (c, t) => _store.Claim(c, t, row.Id, row.Attempts, now, _lease) ? _store.Details(c, t, row.Id) : null);
        if (details is null) return Outcome.Skipped;

        var notification = details.Notification;
        var link = notification.Entity is { } entity && notification.RecordId is { } record ? _link(entity, record) : null;
        var message = new ChannelMessage(row.Channel, notification.Id, notification.Definition,
            new ChannelRecipient(details.Recipient.Subject, details.Recipient.DisplayName, details.Recipient.Email),
            SubjectOf(notification.MessageText), notification.MessageText, notification.MessageKey, link);
        var result = await ChannelInvoker.SendAsync(channel, message, _timeout, cancellationToken).ConfigureAwait(false);

        var attempts = details.Delivery.Attempts;
        if (result.IsSent)
            return InTransaction(true, (c, t) => _store.MarkSent(c, t, row.Id, now)) ? Outcome.Sent : Outcome.Skipped;
        var error = result.Error ?? "The adapter reported a failure.";
        if (attempts >= MaxAttempts)
            return InTransaction(true, (c, t) => _store.Fail(c, t, row.Id, error)) ? Outcome.Failed : Outcome.Skipped;
        var next = now + Backoff[Math.Min(attempts, Backoff.Count) - 1];
        return InTransaction(true, (c, t) => _store.Retry(c, t, row.Id, error, next)) ? Outcome.Retried : Outcome.Skipped;
    }

    private Outcome Unbound(DeliveryRow row) =>
        InTransaction(true, (c, t) => _store.Fail(c, t, row.Id, UnboundMessage(row.Channel))) ? Outcome.Failed : Outcome.Skipped;

    private T InTransaction<T>(bool write, Func<DbConnection, DbTransaction, T> action)
    {
        using var connection = _provider.Connections.Open();
        using var transaction = connection.BeginTransaction();
        var result = action(connection, transaction);
        if (write) transaction.Commit(); else transaction.Rollback();
        return result;
    }
}
