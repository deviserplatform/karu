namespace Karu.Metamodel;

/// <summary>Resolved approval definition; all collections retain declaration order.</summary>
public sealed record ApprovalDef(string Name, string Feature, string Entity, string TriggerField, string TriggerState,
    IReadOnlyList<ApprovalStepDef> Steps, ApprovalCompletionDef OnApproved, ApprovalCompletionDef OnRejected, string? RenamedFrom = null)
{
    private readonly IReadOnlyList<ApprovalStepDef> _steps = Array.AsReadOnly(Steps.ToArray());
    public IReadOnlyList<ApprovalStepDef> Steps { get => _steps; init => _steps = Array.AsReadOnly(value.ToArray()); }
    public string QualifiedName => $"{Naming.PascalCase(Feature)}.{Name}";
}

public sealed record ApprovalStepDef(string Name, ApprovalRuleDef Rule, ApprovalApproverDef Approver, ConditionDef? When = null);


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
