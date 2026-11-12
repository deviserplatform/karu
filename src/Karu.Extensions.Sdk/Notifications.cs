using System.Text.Encodings.Web;
using System.Text.Json;

namespace Karu.Extensions.Sdk;

/// <summary>
/// The one contract of a notification channel adapter (add-notifications design D8). Implement it (or derive from
/// <see cref="NotificationChannel"/>) in an extension project, give the class a public parameterless constructor and bind
/// it in <c>infra/notifications.yaml</c> by its simple class name. Delivery is at-least-once: the platform may call
/// <see cref="SendAsync"/> again for a message after a crash, so an adapter should tolerate a repeated
/// <see cref="ChannelMessage.NotificationId"/>. An adapter answers <see cref="ChannelResult.Sent()"/> or
/// <see cref="ChannelResult.Failed"/>; an exception counts as failed. A send is cut off after 30 s through
/// <paramref name="cancellationToken"/>.
/// </summary>
public interface INotificationChannel
{
    Task<ChannelResult> SendAsync(ChannelMessage message, CancellationToken cancellationToken);
}

/// <summary>Base class of channel adapters, the notification counterpart of <see cref="Rule"/> and friends.</summary>
public abstract class NotificationChannel : INotificationChannel
{
    public abstract Task<ChannelResult> SendAsync(ChannelMessage message, CancellationToken cancellationToken);
}

/// <summary>Who a message goes to: the stable user subject (e.g. <c>dev:manager.dev</c>), the display name and the email
/// address, or null when the user has none.</summary>
public sealed record ChannelRecipient(string Subject, string DisplayName, string? Email)
{
    public string Subject { get; init; } = string.IsNullOrEmpty(Subject)
        ? throw new ArgumentException("A channel recipient needs a subject.", nameof(Subject))
        : Subject;

    public string DisplayName { get; init; } = DisplayName ?? throw new ArgumentNullException(nameof(DisplayName));

    internal void Write(Utf8JsonWriter w)
    {
        w.WriteStartObject();
        w.WriteString("subject", Subject);
        w.WriteString("displayName", DisplayName);
        w.WriteString("email", Email);
        w.WriteEndObject();
    }

    internal static ChannelRecipient Read(JsonElement json)
    {
        Notification.RequireObject(json, "recipient");
        Notification.Known(json, "recipient", "subject", "displayName", "email");
        return new ChannelRecipient(Notification.String(json, "subject", "recipient"),
            Notification.String(json, "displayName", "recipient"), Notification.OptionalString(json, "email", "recipient"));
    }
}

/// <summary>
/// One delivery handed to an adapter. <see cref="Subject"/> is the message text cut to 120 characters (the last one
/// <c>…</c> when cut), <see cref="Body"/> the full text, <see cref="MessageKey"/> the label key of the text, and
/// <see cref="Link"/> the app-relative route of the record's detail page (e.g. <c>/catalogue/product/7</c>), null when
/// there is none. JSON (camelCase): <c>{"channel":"log","notificationId":12,"definition":"Catalogue.ProductAwaitsApproval",
/// "recipient":{"subject":"dev:manager.dev","displayName":"manager.dev","email":null},"subject":"…","body":"…",
/// "messageKey":"…","link":"/catalogue/product/7"}</c>; every property is always written.
/// </summary>
public sealed record ChannelMessage(string Channel, long NotificationId, string Definition, ChannelRecipient Recipient,
    string Subject, string Body, string MessageKey, string? Link)
{
    public string Channel { get; init; } = string.IsNullOrEmpty(Channel)
        ? throw new ArgumentException("A channel message needs a channel name.", nameof(Channel))
        : Channel;

    public string Definition { get; init; } = string.IsNullOrEmpty(Definition)
        ? throw new ArgumentException("A channel message needs a definition.", nameof(Definition))
        : Definition;

    public ChannelRecipient Recipient { get; init; } = Recipient ?? throw new ArgumentNullException(nameof(Recipient));
    public string Subject { get; init; } = Subject ?? throw new ArgumentNullException(nameof(Subject));
    public string Body { get; init; } = Body ?? throw new ArgumentNullException(nameof(Body));
    public string MessageKey { get; init; } = MessageKey ?? throw new ArgumentNullException(nameof(MessageKey));

    /// <summary>The message as JSON (see the type summary).</summary>
    public JsonElement ToJson() => Notification.Build(w =>
    {
        w.WriteStartObject();
        w.WriteString("channel", Channel);
        w.WriteNumber("notificationId", NotificationId);
        w.WriteString("definition", Definition);
        w.WritePropertyName("recipient");
        Recipient.Write(w);
        w.WriteString("subject", Subject);
        w.WriteString("body", Body);
        w.WriteString("messageKey", MessageKey);
        w.WriteString("link", Link);
        w.WriteEndObject();
    });

    /// <summary>Reads a message written by <see cref="ToJson"/>; <c>email</c> and <c>link</c> may be null or left out.</summary>
    /// <exception cref="WireFormatException">A missing or mistyped property, or an unknown one.</exception>
    public static ChannelMessage FromJson(JsonElement json)
    {
        Notification.RequireObject(json, "channel message");
        Notification.Known(json, "channel message", "channel", "notificationId", "definition", "recipient", "subject", "body", "messageKey", "link");
        if (!json.TryGetProperty("notificationId", out var id) || id.ValueKind != JsonValueKind.Number || !id.TryGetInt64(out var notificationId))
            throw new WireFormatException("channel message property 'notificationId' must be an integer");
        if (!json.TryGetProperty("recipient", out var recipient))
            throw new WireFormatException("channel message is missing property 'recipient'");
        try
        {
            return new ChannelMessage(Notification.String(json, "channel", "channel message"), notificationId,
                Notification.String(json, "definition", "channel message"), ChannelRecipient.Read(recipient),
                Notification.String(json, "subject", "channel message"), Notification.String(json, "body", "channel message"),
                Notification.String(json, "messageKey", "channel message"), Notification.OptionalString(json, "link", "channel message"));
        }
        catch (ArgumentException e)
        {
            throw new WireFormatException(e.Message);
        }
    }
}

/// <summary>An adapter's answer: <see cref="IsSent"/>, or failed with an <see cref="Error"/> text (stored as the delivery's
/// last error). JSON: <c>{"sent":true}</c> or <c>{"sent":false,"error":"Mailbox full"}</c>.</summary>
public sealed class ChannelResult
{
    ChannelResult(bool sent, string? error)
    {
        IsSent = sent;
        Error = error;
    }

    /// <summary>True when the adapter delivered the message (named <c>sent</c> in JSON; C# cannot give the property and the
    /// factory <see cref="Sent"/> one name).</summary>
    public bool IsSent { get; }

    /// <summary>The error text of a failed result; null when sent.</summary>
    public string? Error { get; }

    /// <summary>The adapter delivered the message.</summary>
    public static ChannelResult Sent() => new(true, null);

    public static ChannelResult Failed(string error)
    {
        if (string.IsNullOrWhiteSpace(error)) throw new ArgumentException("A failed channel result needs an error text.", nameof(error));
        return new ChannelResult(false, error);
    }

    /// <summary>The result as JSON (see the type summary).</summary>
    public JsonElement ToJson() => Notification.Build(w =>
    {
        w.WriteStartObject();
        w.WriteBoolean("sent", IsSent);
        if (!IsSent) w.WriteString("error", Error);
        w.WriteEndObject();
    });

    /// <summary>Reads a result written by <see cref="ToJson"/>.</summary>
    /// <exception cref="WireFormatException">A missing or mistyped property, a failed result without an error text, a sent
    /// result with one, or an unknown property.</exception>
    public static ChannelResult FromJson(JsonElement json)
    {
        Notification.RequireObject(json, "channel result");
        Notification.Known(json, "channel result", "sent", "error");
        if (!json.TryGetProperty("sent", out var sent) || sent.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw new WireFormatException("channel result property 'sent' must be true or false");
        var error = Notification.OptionalString(json, "error", "channel result");
        if (sent.GetBoolean())
            return error is null ? Sent() : throw new WireFormatException("a sent channel result has no 'error'");
        return string.IsNullOrWhiteSpace(error) ? throw new WireFormatException("a failed channel result needs an 'error' text") : Failed(error);
    }

    public override string ToString() => ToJson().GetRawText();
}

/// <summary>JSON helpers of the channel wire format.</summary>
static class Notification
{
    static readonly JsonWriterOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    internal static JsonElement Build(Action<Utf8JsonWriter> write)
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer, Options)) write(w);
        using var doc = JsonDocument.Parse(buffer.ToArray());
        return doc.RootElement.Clone();
    }

    internal static void RequireObject(JsonElement json, string what)
    {
        if (json.ValueKind != JsonValueKind.Object) throw new WireFormatException($"{what} must be a JSON object, not {json.ValueKind}");
    }

    internal static void Known(JsonElement json, string what, params string[] names)
    {
        foreach (var p in json.EnumerateObject())
            if (!names.Contains(p.Name, StringComparer.Ordinal))
                throw new WireFormatException($"{what} has an unknown property '{p.Name}'");
    }

    internal static string String(JsonElement json, string name, string what)
    {
        if (!json.TryGetProperty(name, out var p)) throw new WireFormatException($"{what} is missing property '{name}'");
        if (p.ValueKind != JsonValueKind.String) throw new WireFormatException($"{what} property '{name}' must be a string");
        return p.GetString()!;
    }

    internal static string? OptionalString(JsonElement json, string name, string what)
    {
        if (!json.TryGetProperty(name, out var p) || p.ValueKind == JsonValueKind.Null) return null;
        if (p.ValueKind != JsonValueKind.String) throw new WireFormatException($"{what} property '{name}' must be a string or null");
        return p.GetString();
    }
}
