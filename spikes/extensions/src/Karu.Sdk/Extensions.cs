namespace Karu.Sdk;

/// <summary>Binds an implementation to a contract declared in YAML (<c>contracts:</c>).</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true, AllowMultiple = false)]
public sealed class KaruContractAttribute(string name) : Attribute
{
    public string Name { get; } = name;
}

/// <summary>A typed view over an untyped <see cref="Record"/>. Implemented by source-generated types.</summary>
public interface IRecordView<TSelf> where TSelf : IRecordView<TSelf>
{
    static abstract string EntityName { get; }
    static abstract TSelf Wrap(Record record);
    Record Record { get; }
}

public enum ExtensionKind { Calculation, Rule }

/// <summary>Marker for everything the loader discovers.</summary>
public interface IExtension
{
    ExtensionKind Kind { get; }
    /// <summary>Entity the implementation was compiled against; null for untyped implementations.</summary>
    string? InputEntity { get; }
}

public interface ICalculation : IExtension
{
    Type OutputType { get; }
    object? Invoke(Record input);
}

public interface IRule : IExtension
{
    RuleResult Invoke(Record input);
}

public sealed record FieldError(string? Field, string Message);

public sealed record RuleResult(bool Valid, IReadOnlyList<FieldError> Errors)
{
    public static RuleResult Ok { get; } = new(true, []);
    public static RuleResult Fail(string? field, string message) => new(false, [new FieldError(field, message)]);
}

// ---- Untyped bases (ADR-0004, step 1) ----

public abstract class Calculation<TOut> : ICalculation
{
    public ExtensionKind Kind => ExtensionKind.Calculation;
    public virtual string? InputEntity => null;
    public Type OutputType => typeof(TOut);
    public abstract TOut Calculate(Record input);
    object? ICalculation.Invoke(Record input) => Calculate(input);
}

public abstract class Rule : IRule
{
    public ExtensionKind Kind => ExtensionKind.Rule;
    public virtual string? InputEntity => null;
    public abstract RuleResult Check(Record input);
    RuleResult IRule.Invoke(Record input) => Check(input);
}

// ---- Typed bases (ADR-0004, step 2), used by source-generated contract bases ----

public abstract class Calculation<TIn, TOut> : ICalculation where TIn : IRecordView<TIn>
{
    public ExtensionKind Kind => ExtensionKind.Calculation;
    public string? InputEntity => TIn.EntityName;
    public Type OutputType => typeof(TOut);
    public abstract TOut Calculate(TIn input);
    object? ICalculation.Invoke(Record input) => Calculate(TIn.Wrap(input));
}

public abstract class Rule<TIn> : IRule where TIn : IRecordView<TIn>
{
    public ExtensionKind Kind => ExtensionKind.Rule;
    public string? InputEntity => TIn.EntityName;
    public abstract RuleResult Check(TIn input);
    RuleResult IRule.Invoke(Record input) => Check(TIn.Wrap(input));
}
