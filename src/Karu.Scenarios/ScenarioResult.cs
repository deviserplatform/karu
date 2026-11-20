using Karu.Data.Records;
using Karu.Model.Diagnostics;

namespace Karu.Scenarios;

public enum ScenarioPhase { Preparation, Setup, Action, Expectation, Cleanup }
public enum ScenarioOutcome { Success, Rejected, Forbidden, UnexpectedFailure }
public sealed record ScenarioMismatch(ScenarioLocation Location, string Expected, string Actual);
public sealed record ScenarioResult(string Name, ScenarioLocation Location, bool Passed, ScenarioPhase Phase,
    ScenarioOutcome Outcome, IReadOnlyList<FieldError> Errors, IReadOnlyList<ScenarioMismatch> Mismatches);
public sealed record ScenarioPreparationResult(ScenarioPreparedSuite? Suite, IReadOnlyList<Diagnostic> Diagnostics,
    IReadOnlyList<ScenarioMismatch> Problems)
{
    public bool Succeeded => Suite != null && Problems.Count == 0 && !Diagnostics.Any(d => d.Severity == Severity.Error);
}

/// <summary>Only safe, positioned expected/actual text crosses the runner's reporting boundary.</summary>
public sealed class ScenarioFailure(ScenarioPhase phase, ScenarioMismatch problem) : Exception(problem.Actual)
{
    public ScenarioPhase Phase { get; } = phase;
    public ScenarioMismatch Problem { get; } = problem;
}
