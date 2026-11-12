using Karu.Extensions.Sdk;

namespace Channels.Extensions.First
{
    public sealed class TwinChannel : NotificationChannel
    {
        public override Task<ChannelResult> SendAsync(ChannelMessage message, CancellationToken cancellationToken) =>
            Task.FromResult(ChannelResult.Sent());
    }
}

namespace Channels.Extensions.Second
{
    public sealed class TwinChannel : NotificationChannel
    {
        public override Task<ChannelResult> SendAsync(ChannelMessage message, CancellationToken cancellationToken) =>
            Task.FromResult(ChannelResult.Sent());
    }
}
