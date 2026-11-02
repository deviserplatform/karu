using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Data.Records;

/// <summary>
/// D8 step 4 of the save pipeline (add-extension-sdk, business-rules spec "When rules run"), shared by
/// <see cref="RecordService"/> and <c>CommandService</c>. It runs after the field checks and the calculations, inside the
/// save's transaction, on the record <see cref="RecordCalculations.ForRules"/> builds (every field readable).
/// <para>Order: the entity's rules, then the command's (an explicit <c>kind: create</c> or <c>kind: update</c>
/// command's rules on create and update; a custom command's on run), each list in declaration order. Every rule runs,
/// and every <see cref="RuleError"/> becomes <c>FieldError(field, "rule", message)</c> in that order (never re-sorted
/// by field). An <c>InvocationResult.Failure</c>, or a result that is not a rule outcome, throws
/// <see cref="ExtensionFailedException"/>, which rolls the save back.</para>
/// </summary>
internal sealed class RecordRules(IExtensionInvoker? extensions)
{
    /// <summary>The error code of a rule error.</summary>
    public const string Code = "rule";

    /// <summary>The rules of a create: the entity's, then those of its explicit <c>kind: create</c> command.</summary>
    public static IReadOnlyList<string> ForCreate(AppModel model, EntityDef entity) =>
        WithCommand(entity, Access.ExplicitCommand(model, entity, CommandKind.Create));

    /// <summary>The rules of an update: the entity's, then those of its explicit <c>kind: update</c> command.</summary>
    public static IReadOnlyList<string> ForUpdate(AppModel model, EntityDef entity) =>
        WithCommand(entity, Access.ExplicitCommand(model, entity, CommandKind.Update));

    /// <summary>The rules of a custom command's run: the entity's, then the command's.</summary>
    public static IReadOnlyList<string> ForCommand(EntityDef entity, CommandDef command) => WithCommand(entity, command);

    private static IReadOnlyList<string> WithCommand(EntityDef entity, CommandDef? command) =>
        command is null || command.Rules.Count == 0 ? entity.Rules : [.. entity.Rules, .. command.Rules];

    /// <summary>
    /// Runs every rule of <paramref name="rules"/> on <paramref name="record"/>, in order, and returns their errors in
    /// rule order (empty when all pass or there are no rules; no invoker call then).
    /// </summary>
    public List<FieldError> Check(IReadOnlyList<string> rules, EntityRecord record)
    {
        var errors = new List<FieldError>();
        if (rules.Count == 0) return errors;
        if (extensions is null)
            throw new InvalidOperationException(
                $"{record.Entity} has rules, so the record and command services need an extension invoker (IExtensionInvoker); none was given.");

        var input = record.ToJson();
        foreach (var rule in rules)
        {
            var outcome = extensions.InvokeAsync(rule, input).GetAwaiter().GetResult();
            if (outcome.Failure is { } failure) throw new ExtensionFailedException(outcome.Contract, failure);
            if (outcome.Valid is null)
                throw new ExtensionFailedException(rule, Karu.Extensions.InProcessInvoker.Failed(rule, "the invoker returned no rule outcome."));
            foreach (var error in outcome.Errors)
                errors.Add(new FieldError(error.Field, Code, error.Message));
        }
        return errors;
    }
}
