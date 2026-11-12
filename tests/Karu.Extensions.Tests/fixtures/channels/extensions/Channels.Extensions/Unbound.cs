using Karu.Extensions.Sdk;

namespace Channels.Extensions;

// Classes the fixture binds only in test variants of infra/notifications.yaml. None is a contract: KARU920 must stay quiet.

public abstract class AbstractChannel : NotificationChannel
{
}

/// <summary>Reuses the built-in name LogChannel.</summary>
public sealed class LogChannel : NotificationChannel
{
    public override Task<ChannelResult> SendAsync(ChannelMessage message, CancellationToken cancellationToken) =>
        Task.FromResult(ChannelResult.Sent());
}

public sealed class NeedsArgumentChannel(string host) : NotificationChannel
{
    public string Host { get; } = host;

    public override Task<ChannelResult> SendAsync(ChannelMessage message, CancellationToken cancellationToken) =>
        Task.FromResult(ChannelResult.Sent());
}

internal sealed class HiddenChannel : NotificationChannel
{
    public override Task<ChannelResult> SendAsync(ChannelMessage message, CancellationToken cancellationToken) =>
        Task.FromResult(ChannelResult.Sent());
}

/// <summary>Named like an adapter but does not implement the contract, so it never counts.</summary>
public sealed class PlainChannel
{
}

public sealed class ThrowingConstructorChannel : NotificationChannel
{
    public ThrowingConstructorChannel() => throw new InvalidOperationException("no config");

    public override Task<ChannelResult> SendAsync(ChannelMessage message, CancellationToken cancellationToken) =>
        Task.FromResult(ChannelResult.Sent());
}
