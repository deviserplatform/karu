using Karu.Extensions.Sdk;

namespace Karu.Runtime;

/// <summary>
/// The built-in <c>LogChannel</c> adapter (add-notifications design D10): writes one Information entry per delivery,
/// <c>Notification {Id} {Definition} to {Recipient}: {Text}</c>, and answers sent. The category is <see cref="Category"/>.
/// It writes message texts to the log, so the runtime starts with it only in Development.
/// </summary>
public sealed class LogChannel(ILogger logger) : INotificationChannel
{
    /// <summary>The logger category of every entry.</summary>
    public const string Category = "Karu.Notifications";

    /// <summary>Why a start outside Development is refused (exit 2) when a channel binds <c>LogChannel</c>.</summary>
    public const string RefusedMessage =
        "LogChannel writes message texts to the log and runs only in Development; remove it from infra/notifications.yaml.";

    public Task<ChannelResult> SendAsync(ChannelMessage message, CancellationToken cancellationToken)
    {
        logger.LogInformation("Notification {Id} {Definition} to {Recipient}: {Text}",
            message.NotificationId, message.Definition, message.Recipient.Subject, message.Body);
        return Task.FromResult(ChannelResult.Sent());
    }
}
