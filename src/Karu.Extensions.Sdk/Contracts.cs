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
