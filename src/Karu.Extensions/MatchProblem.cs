namespace Karu.Extensions;

/// <summary>What is wrong between a contract and the extension classes (design D6, step 4). The model side maps each
/// kind to a code: NotImplemented KARU915, UnknownContract KARU916, WrongKind KARU917, WrongOutput KARU918, Duplicate
/// KARU919, and NoAttribute, NotPublic, NoParameterlessConstructor, NotCreatable and NeitherHandle KARU920.</summary>
public enum MatchProblemKind
{
    NotImplemented,
    UnknownContract,
    WrongKind,
    WrongOutput,
    Duplicate,
    NoAttribute,
    NotPublic,
    NoParameterlessConstructor,
    NotCreatable,
    NeitherHandle,
}

/// <summary>
/// One mismatch, neutral of diagnostic codes and YAML positions. <see cref="Contract"/> is the qualified contract name
/// (from the model for <see cref="MatchProblemKind.NotImplemented"/>, from the attribute otherwise; null for
/// <see cref="MatchProblemKind.NoAttribute"/>). <see cref="Type"/> and <see cref="Location"/> are null only for
/// <see cref="MatchProblemKind.NotImplemented"/>. <see cref="Message"/> produces the pinned text of design D4.
/// </summary>
public sealed record MatchProblem(MatchProblemKind Kind, string? Contract, Type? Type, SourceLocation? Location)
{
    /// <summary>NotImplemented: the declared kind ("calculation", "rule", "command handler", "event handler",
    /// "approverResolver" or "rowFilter", add-handlers-and-events design D4). WrongKind: the declared kind, with
    /// <see cref="Actual"/> the class's kind. WrongOutput: the declared output (e.g. bool), with <see cref="Actual"/>
    /// what the class returns (e.g. decimal).</summary>
    public string? Expected { get; init; }
    /// <summary>See <see cref="Expected"/>. NoAttribute, NotPublic and NoParameterlessConstructor: the base it derives
    /// from (Calculation, Rule, CommandHandler, EventSubscriber, ApproverResolver, RowFilter, or the interface ICalculation,
    /// IRule, ICommandHandler, IEventSubscriber, IApproverResolver, IRowFilter). NotCreatable: the constructor's exception message.</summary>
    public string? Actual { get; init; }
    /// <summary>UnknownContract: the closest declared contract (did-you-mean), or null.</summary>
    public string? Suggestion { get; init; }
    /// <summary>Duplicate: the class that implements the contract first, and its location.</summary>
    public Type? First { get; init; }
    public SourceLocation? FirstLocation { get; init; }
    /// <summary>NotImplemented: the extension projects (assembly names) searched, in load order; empty for none.</summary>
    public IReadOnlyList<string> Projects { get; init; } = [];

    /// <summary>The message as <c>karu validate</c> prints it; source paths are shown relative to
    /// <paramref name="modelRoot"/> when inside it (<see cref="SourceLocator.Show"/>).</summary>
    public string Message(string? modelRoot) => Kind switch
    {
        MatchProblemKind.NotImplemented => Projects.Count == 0
            ? $"contract '{Contract}' ({Expected}) has no implementation; the model has no extension projects"
            : $"contract '{Contract}' ({Expected}) has no implementation in {string.Join(", ", Projects)}",
        MatchProblemKind.UnknownContract =>
            $"{Type!.Name} implements contract '{Contract}', which the model does not declare" +
            (Suggestion is null ? "" : $"; did you mean '{Suggestion}'?"),
        MatchProblemKind.WrongKind =>
            $"{Type!.Name} implements contract '{Contract}' as {A(Actual!)}, but the model declares it as {A(Expected!)}",
        MatchProblemKind.WrongOutput => $"{Type!.Name} returns {Actual}, but contract '{Contract}' declares output {Expected}",
        MatchProblemKind.Duplicate =>
            $"contract '{Contract}' is already implemented by {First!.FullName} " +
            $"({SourceLocator.Show(FirstLocation!.File, modelRoot)}:{FirstLocation.Line})",
        MatchProblemKind.NoAttribute => $"{Type!.Name} derives from {Actual} but has no [KaruContract] attribute",
        MatchProblemKind.NotPublic => $"{Type!.Name} derives from {Actual} but is not public",
        MatchProblemKind.NoParameterlessConstructor => $"{Type!.Name} derives from {Actual} but has no public parameterless constructor",
        MatchProblemKind.NotCreatable => $"{Type!.Name} could not be created: {Actual}",
        MatchProblemKind.NeitherHandle => $"{Type!.Name} must override Handle(record, input) or Handle(record, input, context).",
        _ => throw new InvalidOperationException($"Unknown match problem {Kind}"),
    };

    /// <summary>The word with its indefinite article: "a rule", "an event handler".</summary>
    static string A(string word) => ("aeiouAEIOU".Contains(word[0]) ? "an " : "a ") + word;
}
