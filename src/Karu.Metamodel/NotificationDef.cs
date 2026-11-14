namespace Karu.Metamodel;

/// <summary>What fires a notification rule: a domain event, or an event of an approval run.</summary>
public enum NotificationTriggerKind { Event, Approval }

/// <summary>The approval events a rule can name. <c>Escalated</c> is appended last so the integer values of the others
/// never shift; it fires when an overdue step is escalated and applies to steps that declare <c>escalate</c>.</summary>
public enum ApprovalNotificationEvent { Requested, Decided, Completed, Escalated }

/// <summary>Who a rule tells: the holders of a role, the approvers of the step just activated, or the user who started the run.</summary>
public enum NotificationRecipientKind { Role, Approvers, Requester }

/// <summary>What fires a rule. <see cref="Source"/> is the qualified event (<c>Catalogue.ProductRepriced</c>) or approval
/// (<c>Catalogue.ProductApproval</c>) name; the builder resolves it, the model rules check that it exists.</summary>
public sealed record NotificationTriggerDef
{
    /// <summary>Refuses an undefined kind, an empty source, an event trigger with an approval event or a step, and an
    /// approval trigger without an approval event. Semantic errors (a step with <c>completed</c>, an unknown source) are
    /// not refused here: the model rules report them.</summary>
    public NotificationTriggerDef(NotificationTriggerKind kind, string source, ApprovalNotificationEvent? approvalEvent = null, string? step = null)
    {
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        if (string.IsNullOrEmpty(source)) throw new ArgumentException("A trigger names its event or approval", nameof(source));
        if (kind == NotificationTriggerKind.Event && approvalEvent != null)
            throw new ArgumentException("An event trigger has no approval event", nameof(approvalEvent));
        if (kind == NotificationTriggerKind.Event && step != null)
            throw new ArgumentException("An event trigger has no step", nameof(step));
        if (kind == NotificationTriggerKind.Approval && approvalEvent == null)
            throw new ArgumentException("An approval trigger needs an approval event", nameof(approvalEvent));
        if (approvalEvent is { } e && !Enum.IsDefined(e)) throw new ArgumentOutOfRangeException(nameof(approvalEvent));
        Kind = kind; Source = source; ApprovalEvent = approvalEvent; Step = step;
    }

    public NotificationTriggerKind Kind { get; }
    public string Source { get; }
    public ApprovalNotificationEvent? ApprovalEvent { get; }
    /// <summary>Optional step filter of an approval trigger (<c>requested</c>, <c>decided</c>); null for every step.</summary>
    public string? Step { get; }
}

/// <summary>Who a rule tells. <see cref="Role"/> is set for <see cref="NotificationRecipientKind.Role"/> only.</summary>
public sealed record NotificationRecipientDef
{
    /// <summary>Refuses an undefined kind, a role recipient without a role and any other recipient with one.</summary>
    public NotificationRecipientDef(NotificationRecipientKind kind, string? role = null)
    {
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        if (kind == NotificationRecipientKind.Role && string.IsNullOrEmpty(role))
            throw new ArgumentException("A role recipient names its role", nameof(role));
        if (kind != NotificationRecipientKind.Role && role != null)
            throw new ArgumentException("Only a role recipient carries a role", nameof(role));
        Kind = kind; Role = role;
    }

    public NotificationRecipientKind Kind { get; }
    public string? Role { get; }
}

/// <summary>A notification rule of a feature. Placeholders are the <c>{field}</c> names of <c>Message.Text</c> in text
/// order, each once.</summary>
public sealed record NotificationDef
{
    readonly IReadOnlyList<string> _placeholders;

    /// <summary>Refuses an empty name or feature and null parts.</summary>
    public NotificationDef(string name, string feature, NotificationTriggerDef trigger, NotificationRecipientDef to, Label message,
        IReadOnlyList<string> placeholders, string? renamedFrom = null)
    {
        if (string.IsNullOrEmpty(name)) throw new ArgumentException("A rule has a name", nameof(name));
        if (string.IsNullOrEmpty(feature)) throw new ArgumentException("A rule belongs to a feature", nameof(feature));
        Name = name; Feature = feature;
        Trigger = trigger ?? throw new ArgumentNullException(nameof(trigger));
        To = to ?? throw new ArgumentNullException(nameof(to));
        Message = message ?? throw new ArgumentNullException(nameof(message));
        _placeholders = Array.AsReadOnly((placeholders ?? throw new ArgumentNullException(nameof(placeholders))).ToArray());
        RenamedFrom = renamedFrom;
    }

    public string Name { get; }
    public string Feature { get; }
    public NotificationTriggerDef Trigger { get; }
    public NotificationRecipientDef To { get; }
    public Label Message { get; }
    public IReadOnlyList<string> Placeholders => _placeholders;
    public string? RenamedFrom { get; }

    /// <summary>Feature qualifier and name, e.g. <c>Catalogue.ProductAwaitsApproval</c>.</summary>
    public string QualifiedName => $"{Naming.PascalCase(Feature)}.{Name}";
}
