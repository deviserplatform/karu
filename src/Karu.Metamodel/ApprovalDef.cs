namespace Karu.Metamodel;

/// <summary>Resolved approval definition; all collections retain declaration order.</summary>
public sealed record ApprovalDef(string Name, string Feature, string Entity, string TriggerField, string TriggerState,
    IReadOnlyList<ApprovalStepDef> Steps, ApprovalCompletionDef OnApproved, ApprovalCompletionDef OnRejected, string? RenamedFrom = null)
{
    private readonly IReadOnlyList<ApprovalStepDef> _steps = Array.AsReadOnly(Steps.ToArray());
    public IReadOnlyList<ApprovalStepDef> Steps { get => _steps; init => _steps = Array.AsReadOnly(value.ToArray()); }
    public string QualifiedName => $"{Naming.PascalCase(Feature)}.{Name}";

    /// <summary>True when any step declares <c>escalate</c> (the built-in escalation job runs then).</summary>
    public bool Escalates => Steps.Any(s => s.Escalate != null);
}

/// <param name="Escalate">The step's escalation, or null when the step never escalates.</param>
public sealed record ApprovalStepDef(string Name, ApprovalRuleDef Rule, ApprovalApproverDef Approver, ConditionDef? When = null,
    ApprovalEscalationDef? Escalate = null);

/// <summary>An overdue step's escalation: after <see cref="After"/> the users of <see cref="Role"/> are added as approvers.</summary>
public sealed record ApprovalEscalationDef
{
    /// <summary>The shortest delay: the escalation job runs once a minute.</summary>
    public static TimeSpan MinAfter { get; } = TimeSpan.FromMinutes(1);

    /// <summary>Refuses a delay under one minute, an empty <paramref name="afterText"/> or role, and role <c>System</c>
    /// (not a role people hold). Whether the role is declared or may read the entity is a model rule (KARU821).</summary>
    /// <param name="after">The delay.</param>
    /// <param name="afterText">The canonical ISO 8601 text of the delay, for example <c>P2D</c>, stored with the step.</param>
    /// <param name="role">The role whose users are added.</param>
    public ApprovalEscalationDef(TimeSpan after, string afterText, string role)
    {
        if (after < MinAfter) throw new ArgumentOutOfRangeException(nameof(after), after, "An escalation delay is at least one minute");
        if (string.IsNullOrEmpty(afterText)) throw new ArgumentException("An escalation keeps its delay as ISO 8601 text", nameof(afterText));
        if (string.IsNullOrEmpty(role)) throw new ArgumentException("An escalation names its role", nameof(role));
        if (role == "System") throw new ArgumentException("System is not a role people hold; name an application role", nameof(role));
        After = after; AfterText = afterText; Role = role;
    }

    public TimeSpan After { get; }
    public string AfterText { get; }
    public string Role { get; }
}


public sealed record ApprovalRuleDef
{
    public ApprovalRuleDef(ApprovalRuleKind kind, int atLeast = 0)
    {
        if (kind == ApprovalRuleKind.AtLeast && atLeast <= 0) throw new ArgumentOutOfRangeException(nameof(atLeast));
        if (kind != ApprovalRuleKind.AtLeast && atLeast != 0) throw new ArgumentException("Only atLeast rules carry a count", nameof(atLeast));
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        Kind = kind; AtLeast = atLeast;
    }
    public ApprovalRuleKind Kind { get; }
    public int AtLeast { get; }
    public static ApprovalRuleDef Any { get; } = new(ApprovalRuleKind.Any);
    public static ApprovalRuleDef All { get; } = new(ApprovalRuleKind.All);
    public static ApprovalRuleDef AtLeastCount(int count) => count > 0 ? new(ApprovalRuleKind.AtLeast, count)
        : throw new ArgumentOutOfRangeException(nameof(count));
}

public enum ApprovalRuleKind { Any, All, AtLeast }
public enum ApprovalApproverKind { Role, Resolver }

/// <summary>Discriminated role/resolver reference, independent of identity infrastructure.</summary>
public sealed record ApprovalApproverDef(ApprovalApproverKind Kind, string Name, ContractDef? Resolver = null);

public sealed record ApprovalCompletionDef(string Command, IReadOnlyList<ApprovalInputBindingDef> Inputs)
{
    private readonly IReadOnlyList<ApprovalInputBindingDef> _inputs = Array.AsReadOnly(Inputs.ToArray());
    public IReadOnlyList<ApprovalInputBindingDef> Inputs { get => _inputs; init => _inputs = Array.AsReadOnly(value.ToArray()); }
}
public sealed record ApprovalInputBindingDef(string Input, ApprovalInputSourceDef Source);
public sealed record ApprovalInputSourceDef(ApprovalInputSourceKind Kind, string? Name = null);
public enum ApprovalInputSourceKind { Comment }
