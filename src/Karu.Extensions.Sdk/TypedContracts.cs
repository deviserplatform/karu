namespace Karu.Extensions.Sdk;

/// <summary>A typed view over the existing immutable entity record.</summary>
public interface IRecordView<TSelf> where TSelf : IRecordView<TSelf>
{
    static abstract TSelf Wrap(EntityRecord record);
}

/// <summary>Typed bridge preserving the existing untyped calculation contract.</summary>
public abstract class Calculation<TIn, TOut> : Calculation<TOut> where TIn : IRecordView<TIn>
{
    public sealed override TOut Calculate(EntityRecord record) => Calculate(TIn.Wrap(record));
    public abstract TOut Calculate(TIn input);
}

/// <summary>Typed bridge preserving the existing untyped rule contract.</summary>
public abstract class Rule<TIn> : Rule where TIn : IRecordView<TIn>
{
    public sealed override RuleResult Check(EntityRecord record) => Check(TIn.Wrap(record));
    public abstract RuleResult Check(TIn input);
}
