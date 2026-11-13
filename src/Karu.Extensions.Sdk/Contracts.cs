namespace Karu.Extensions.Sdk;

/// <summary>Binds an implementation class to a contract declared in YAML (<c>contracts:</c>), by its qualified name
/// <c>&lt;Feature&gt;.&lt;Name&gt;</c>, e.g. <c>[KaruContract("Catalogue.IsPremium")]</c>.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true, AllowMultiple = false)]
public sealed class KaruContractAttribute(string qualifiedName) : Attribute
{
    public string QualifiedName { get; } = qualifiedName;
}

/// <summary>The untyped side of every calculation. Derive from <see cref="Calculation{TOut}"/> instead of implementing
/// this directly.</summary>
public interface ICalculation
{
    /// <summary>The CLR type the calculation returns (<c>TOut</c> of <see cref="Calculation{TOut}"/>).</summary>
    Type OutputType { get; }

    /// <summary>Calculates the value for the record; null is a valid result.</summary>
    object? Calculate(EntityRecord record);
}

/// <summary>The untyped side of every rule. Derive from <see cref="Rule"/> instead of implementing this directly.</summary>
public interface IRule
{
    RuleResult Check(EntityRecord record);
}

/// <summary>Base class of a calculation whose output is <typeparamref name="TOut"/>: string, int, decimal, bool,
/// <see cref="DateOnly"/> or <see cref="DateTime"/> (UTC), or a nullable form, matching the contract's
/// <c>output</c>.</summary>
public abstract class Calculation<TOut> : ICalculation
{
    public Type OutputType => typeof(TOut);

    public abstract TOut Calculate(EntityRecord record);

    object? ICalculation.Calculate(EntityRecord record) => Calculate(record);
}

/// <summary>Base class of a rule: return <see cref="RuleResult.Ok"/> or <see cref="RuleResult.Fail(string?, string)"/>.</summary>
public abstract class Rule : IRule
{
    public abstract RuleResult Check(EntityRecord record);
}

/// <summary>The untyped side of every command handler. Derive from <see cref="CommandHandler"/> instead of implementing
/// this directly.</summary>
public interface ICommandHandler
{
    /// <summary>Handles one command run. <paramref name="record"/> is the record as the command would store it (every
    /// field readable, computed ones included); <paramref name="input"/> holds the command's input values and its
    /// <see cref="EntityRecord.Entity"/> is the command's qualified name, e.g. <c>Catalogue.RepriceProduct</c> (no
    /// fields for an explicit standard command).</summary>
    HandlerResult Handle(EntityRecord record, EntityRecord input);

    /// <summary>Handles one command run with a <see cref="HandlerContext"/> (request id, port clients). The default
    /// calls <see cref="Handle(EntityRecord, EntityRecord)"/>, so a handler that needs no context is unchanged.</summary>
    HandlerResult Handle(EntityRecord record, EntityRecord input, HandlerContext context) => Handle(record, input);
}

/// <summary>Base class of a command handler: return <see cref="HandlerResult.Ok"/>, changes made with
/// <see cref="HandlerResult.Set"/>, or <see cref="HandlerResult.Fail(string?, string)"/>.</summary>
public abstract class CommandHandler : ICommandHandler
{
    /// <summary>Override this form when the handler needs no port. The default throws
    /// <see cref="NotImplementedException"/>: a class overrides this or the context form.</summary>
    public virtual HandlerResult Handle(EntityRecord record, EntityRecord input) =>
        throw new NotImplementedException($"{GetType().Name} overrides neither Handle method.");

    /// <summary>Override this form to use ports and the request id. The default calls the two-argument form.</summary>
    public virtual HandlerResult Handle(EntityRecord record, EntityRecord input, HandlerContext context) => Handle(record, input);
}

/// <summary>The untyped side of every event subscriber. Derive from <see cref="EventSubscriber"/> instead of
/// implementing this directly.</summary>
public interface IEventSubscriber
{
    /// <summary>Handles one event: returns writes in the subscriber's own feature, or a refusal.</summary>
    SubscriberResult Handle(EventRecord e);
}

/// <summary>Base class of an event handler contract. It is not named <c>EventHandler</c>, which clashes with
/// <see cref="System.EventHandler"/> under implicit usings.</summary>
public abstract class EventSubscriber : IEventSubscriber
{
    public abstract SubscriberResult Handle(EventRecord e);
}

/// <summary>The untyped side of an approver resolver. Return configured subject identifiers for a record.</summary>
public interface IApproverResolver
{
    IReadOnlyList<string> Resolve(EntityRecord record);
}

/// <summary>Base class for a pure approver selection contract. The live, read-only record includes readable computed
/// fields. Return stable subject strings, not roles or database IDs; do not make external calls or return writes.
/// Empty lists are valid SDK results; eligibility, provisioning checks and ordinal deduplication belong to activation.</summary>
public abstract class ApproverResolver : IApproverResolver
{
    public abstract IReadOnlyList<string> Resolve(EntityRecord record);
}


/// <summary>The untyped side of a row filter. Derive from <see cref="RowFilter"/> (or the generated
/// <c>&lt;Name&gt;RowFilter</c>) instead of implementing this directly.</summary>
public interface IRowFilter
{
    /// <summary>Returns the condition that narrows which live records of the contract's entity the caller can see, or
    /// null for no restriction. It runs once per request (per read of the entity), so keep it cheap.</summary>
    Condition? Filter(RowFilterContext context);
}

/// <summary>Base class of a row filter: return a <see cref="Condition"/> or null. The query engine ANDs the condition
/// into every compiled read of the entity, so no request can widen it. Throwing fails the request; rows are never
/// returned unfiltered.</summary>
public abstract class RowFilter : IRowFilter
{
    public abstract Condition? Filter(RowFilterContext context);
}
