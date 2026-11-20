using Karu.Data.Records;

namespace Karu.Scenarios;

public sealed record ScenarioStepResult(ScenarioOutcome Outcome, IReadOnlyList<FieldError> Errors,
    IReadOnlyList<string> FailedRules, ScenarioMismatch? Problem = null)
{
    public static ScenarioStepResult Success { get; } = new(ScenarioOutcome.Success, [], []);
    public static ScenarioStepResult Forbidden { get; } = new(ScenarioOutcome.Forbidden, [], []);

    internal static ScenarioStepResult Refusal(IReadOnlyList<FieldError> errors) =>
        new(ScenarioOutcome.Rejected, errors, []);

    internal static ScenarioStepResult Failure(ScenarioLocation location, string actual) =>
        new(ScenarioOutcome.UnexpectedFailure, [], [], new(location, "successful scenario action", actual));
}
