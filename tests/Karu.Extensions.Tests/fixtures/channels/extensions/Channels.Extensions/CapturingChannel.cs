using Karu.Extensions.Sdk;

namespace Channels.Extensions;

/// <summary>Remembers every message it gets in <see cref="Received"/>. A body starting with <c>fail:</c> answers failed with
/// the rest, <c>throw</c> throws an InvalidOperationException, anything else is sent.</summary>
public sealed class CapturingChannel : INotificationChannel
{
    static readonly List<ChannelMessage> Messages = [];

    public static IReadOnlyList<ChannelMessage> Received
    {
        get { lock (Messages) return Messages.ToArray(); }
    }

    public Task<ChannelResult> SendAsync(ChannelMessage message, CancellationToken cancellationToken)
    {
        lock (Messages) Messages.Add(message);
        if (message.Body.StartsWith("fail:", StringComparison.Ordinal)) return Task.FromResult(ChannelResult.Failed(message.Body[5..]));
        if (message.Body == "throw") throw new InvalidOperationException("capture refused");
        return Task.FromResult(ChannelResult.Sent());
    }
}
