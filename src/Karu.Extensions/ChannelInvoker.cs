using System.Globalization;
using Karu.Extensions.Sdk;

namespace Karu.Extensions;

/// <summary>
/// Sends one message through a channel adapter (add-notifications design D8). The message goes through its JSON form
/// first, so an adapter never shares an object with the platform. <see cref="SendAsync"/> never throws for adapter
/// problems: an exception becomes <c>Failed("&lt;ExceptionType&gt;: &lt;message&gt;")</c> (no stack, cut to
/// <see cref="MaxErrorLength"/> characters), a missing answer a failure, and a send that outlasts the timeout
/// <c>Failed("Timed out after 30 s.")</c> (the number is the given timeout in seconds). Only the caller's own
/// cancellation propagates.
/// </summary>
public static class ChannelInvoker
{
    /// <summary>The longest error text kept.</summary>
    public const int MaxErrorLength = 1000;

    /// <summary>The send timeout of the runtime.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);

    /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
    public static async Task<ChannelResult> SendAsync(INotificationChannel channel, ChannelMessage message, TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(channel);
        ArgumentNullException.ThrowIfNull(message);
        if (timeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(timeout), timeout, "The timeout must be positive.");
        cancellationToken.ThrowIfCancellationRequested();

        var copy = ChannelMessage.FromJson(message.ToJson());
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        // Task.Run so an adapter that blocks before its first await still times out.
        var send = Task.Run(() => channel.SendAsync(copy, cts.Token), CancellationToken.None);
        using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var delay = Task.Delay(timeout, delayCts.Token);
        var first = await Task.WhenAny(send, delay).ConfigureAwait(false);
        if (first == send)
        {
            delayCts.Cancel();
            try
            {
                var result = await send.ConfigureAwait(false);
                return result is null ? ChannelResult.Failed("The adapter returned no result.") : result;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception e) { return ChannelResult.Failed(Describe(e)); }
        }

        cts.Cancel();
        _ = send.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted); // observed, never rethrown
        cancellationToken.ThrowIfCancellationRequested();
        return ChannelResult.Failed(string.Create(CultureInfo.InvariantCulture, $"Timed out after {timeout.TotalSeconds:0.###} s."));
    }

    static string Describe(Exception e)
    {
        var text = $"{e.GetType().Name}: {e.Message}";
        return text.Length <= MaxErrorLength ? text : text[..MaxErrorLength];
    }
}
