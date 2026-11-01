namespace Karu.Metamodel;

/// <summary>The availability condition of each record action (design D8), as a <see cref="ConditionDef"/> on the
/// entity's fields. Both the refusal of a single action and the <c>_actions</c> flags use these builders, so a shown
/// button and a refusal cannot disagree. Null means the action has no condition: available on every live record.</summary>
public static class ActionConditions
{
    /// <summary><c>All(Not(readonlyWhen), explicit update availableWhen)</c>, leaving out the parts that are absent.</summary>
    public static ConditionDef? Update(AppModel model, EntityDef entity) =>
        All(entity.ReadonlyWhen is { } r ? new CondNot(r) : null,
            Access.ExplicitCommand(model, entity, CommandKind.Update)?.AvailableWhen);

    /// <summary>The explicit delete command's <c>availableWhen</c>. <c>readonlyWhen</c> does not affect delete.</summary>
    public static ConditionDef? Delete(AppModel model, EntityDef entity) =>
        Access.ExplicitCommand(model, entity, CommandKind.Delete)?.AvailableWhen;

    /// <summary><c>All(&lt;state field&gt; In from, availableWhen)</c>, leaving out the parts that are absent. For a
    /// <c>kind</c> command this is its <c>availableWhen</c> only; use <see cref="Update"/> and <see cref="Delete"/>
    /// for the standard actions.</summary>
    public static ConditionDef? Command(CommandDef command) =>
        All(command.Transition is { } t ? new CondCompare(t.Field, CondOp.In, t.From.Cast<object>().ToArray()) : null,
            command.AvailableWhen);

    static ConditionDef? All(ConditionDef? a, ConditionDef? b) =>
        a == null ? b : b == null ? a : new CondAll([a, b]);
}
