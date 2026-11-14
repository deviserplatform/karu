using System.Text.RegularExpressions;
using Karu.Metamodel;
using Karu.Metamodel.Infra;
using Karu.Model.Yaml;

namespace Karu.Model;

public static partial class MetamodelBuilder
{
    // ---- notifications (the schema has checked the shape; the notification rules check the meaning) ----
    // Semantically invalid input (unknown event, bad placeholder, unbound default) never throws: names are resolved but
    // not looked up, placeholders are taken as written. Only a rule whose approval event is not requested/decided/completed/
    // escalated cannot be expressed and is left out; the model rules report it (KARU818), and a model with
    // errors is never built.

    static readonly Regex PlaceholderPattern = new(@"\{([^{}]+)\}", RegexOptions.Compiled);

    /// <summary>The rules of one feature's <c>notifications:</c> in declaration order.</summary>
    static IReadOnlyList<NotificationDef> BuildNotifications(string feature, YMap root)
    {
        var rules = new List<NotificationDef>();
        foreach (var (key, node) in (root["notifications"] as YMap)?.Entries ?? [])
        {
            if (node is not YMap rule || rule["trigger"] is not YMap trigger || rule["to"] is not YMap to || rule["message"] is not YMap message) continue;
            if (OptionalText(trigger["event"]) is not { } eventName || OptionalText(message["key"]) is not { } messageKey
                || OptionalText(message["text"]) is not { } text) continue;

            NotificationTriggerDef triggerDef;
            if (OptionalText(trigger["approval"]) is { } approval)
            {
                ApprovalNotificationEvent? approvalEvent = eventName switch
                {
                    "requested" => ApprovalNotificationEvent.Requested,
                    "decided" => ApprovalNotificationEvent.Decided,
                    "completed" => ApprovalNotificationEvent.Completed,
                    "escalated" => ApprovalNotificationEvent.Escalated,
                    _ => null,
                };
                if (approvalEvent == null) continue;
                triggerDef = new(NotificationTriggerKind.Approval, Qualify(feature, approval), approvalEvent, OptionalText(trigger["step"]));
            }
            else triggerDef = new(NotificationTriggerKind.Event, Qualify(feature, eventName));

            NotificationRecipientDef recipient;
            if (OptionalText(to["role"]) is { } role) recipient = new(NotificationRecipientKind.Role, role);
            else if (to["approvers"] != null) recipient = new(NotificationRecipientKind.Approvers);
            else if (to["requester"] != null) recipient = new(NotificationRecipientKind.Requester);
            else continue;

            var placeholders = PlaceholderPattern.Matches(text).Select(m => m.Groups[1].Value).Distinct().ToArray();
            rules.Add(new NotificationDef(key.Value, feature, triggerDef, recipient, new Label(messageKey, text), placeholders,
                OptionalText(rule["renamedFrom"]) is { } old ? Qualify(feature, old) : null));
        }
        return rules;
    }

    /// <summary>The binding of <c>infra/notifications.yaml</c>, or <see cref="NotificationBindingDef.Default"/> without the file.</summary>
    static NotificationBindingDef BuildNotificationBinding(LoadedModel loaded)
    {
        if (loaded.Notifications?.Root is not YMap root) return NotificationBindingDef.Default;
        var channels = ((root["channels"] as YMap)?.Entries ?? [])
            .Where(e => e.Value is YMap m && OptionalText(m["adapter"]) != null)
            .Select(e => new ChannelBindingDef(e.Key.Value, OptionalText(((YMap)e.Value)["adapter"])!))
            .ToArray();
        var defaults = (((root["defaults"] as YMap)?["channels"] as YSeq)?.Items ?? []).OfType<YScalar>().Select(s => s.Value).ToArray();
        return new NotificationBindingDef(channels, defaults);
    }
}
