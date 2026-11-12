using System.Security.Cryptography;
using System.Text;
using Karu.Extensions.Sdk;

namespace Runtime.Channels;

/// <summary>Where the adapters leave their calls: one file per adapter in the process base directory. The runtime loads this
/// assembly from a stream, so the adapters know no model folder; the tests (which cannot reference this assembly) tell their
/// calls apart by the unique sku in every message body. Line: notificationId, outcome, message JSON.</summary>
public static class CallLog
{
    public static string Directory => AppContext.BaseDirectory;

    public static string FileOf(string adapter) => Path.Combine(Directory, adapter + ".calls");

    public static void Record(string adapter, ChannelMessage message, string outcome)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes($"{message.NotificationId}\t{outcome}\t{message.ToJson().GetRawText()}\n");
        // Hosts of parallel tests append to the same file: share it and write each line with one call.
        using var stream = new FileStream(FileOf(adapter), FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        stream.Write(bytes);
    }
}

/// <summary>Sends every message.</summary>
public sealed class CapturingChannel : NotificationChannel
{
    public override Task<ChannelResult> SendAsync(ChannelMessage message, CancellationToken cancellationToken)
    {
        CallLog.Record("capture", message, "sent");
        return Task.FromResult(ChannelResult.Sent());
    }
}

/// <summary>Fails the first attempt of each message text ("Mailbox busy") and sends every later one.</summary>
public sealed class FlakyChannel : NotificationChannel
{
    public override Task<ChannelResult> SendAsync(ChannelMessage message, CancellationToken cancellationToken)
    {
        // Keyed by the text (it carries the test's unique sku), not by the notification id: ids repeat from database to database.
        var seen = Path.Combine(CallLog.Directory, "flaky-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(message.Body)))[..24] + ".seen");
        if (!File.Exists(seen))
        {
            File.WriteAllText(seen, "");
            CallLog.Record("flaky", message, "failed");
            return Task.FromResult(ChannelResult.Failed("Mailbox busy"));
        }
        CallLog.Record("flaky", message, "sent");
        return Task.FromResult(ChannelResult.Sent());
    }
}

/// <summary>Always fails.</summary>
public sealed class FailingChannel : NotificationChannel
{
    public override Task<ChannelResult> SendAsync(ChannelMessage message, CancellationToken cancellationToken)
    {
        CallLog.Record("failing", message, "failed");
        return Task.FromResult(ChannelResult.Failed("Server unreachable"));
    }
}

/// <summary>Takes 2 s (stops early when cancelled) and then sends.</summary>
public sealed class SlowChannel : NotificationChannel
{
    public override async Task<ChannelResult> SendAsync(ChannelMessage message, CancellationToken cancellationToken)
    {
        CallLog.Record("slow", message, "started");
        await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken).ConfigureAwait(false);
        CallLog.Record("slow", message, "sent");
        return ChannelResult.Sent();
    }
}
