using System.Text.Json;
using Karu.Model.Scenarios;

namespace Karu.Scenarios;

/// <summary>Runs every case independently, including cleanup, before returning any pass/fail result.</summary>
public static class ScenarioRunner
{
    public static IReadOnlyList<ScenarioResult> Run(ScenarioPreparedSuite suite, IReadOnlyList<ScenarioCase>? selected = null)
    {
        var results = new List<ScenarioResult>();
        foreach (var scenario in selected ?? suite.Cases)
        {
            var problems = new List<ScenarioMismatch>();
            var phase = ScenarioPhase.Setup;
            var last = ScenarioStepResult.Success;
            ScenarioContext? context = null;
            try
            {
                var feature = suite.Loaded.Features.Single(f => f.ScenarioSuite?.Cases.Any(c => ReferenceEquals(c, scenario)) == true).Folder;
                context = suite.OpenCase(scenario, inner => new ScenarioRuleObserver(inner, suite.Model));
                new ScenarioSeeder(context).Seed(feature);
                phase = ScenarioPhase.Action;
                var steps = new ScenarioSteps(context);
                var stopped = false;
                for (var i = 0; i < scenario.Steps.Count; i++)
                {
                    var step = scenario.Steps[i];
                    last = steps.Execute(feature, step);
                    if (last.Outcome == ScenarioOutcome.UnexpectedFailure || i < scenario.Steps.Count - 1 && last.Outcome != ScenarioOutcome.Success)
                    {
                        problems.Add(last.Problem ?? new(ScenarioLocation.At(step.Source), "successful action before the final expectation", Actual(last)));
                        stopped = true; break;
                    }
                }
                if (!stopped)
                {
                    phase = ScenarioPhase.Expectation;
                    var expected = scenario.Expect["rejected"] != null ? ScenarioOutcome.Rejected : scenario.Expect["forbidden"] != null ? ScenarioOutcome.Forbidden : ScenarioOutcome.Success;
                    if (last.Outcome != expected)
                    {
                        var at = scenario.Expect["rejected"] ?? scenario.Expect["forbidden"] ?? scenario.Steps[^1].Values;
                        problems.Add(new(ScenarioLocation.At(at.Source), expected.ToString(), Actual(last)));
                    }
                    else if (expected == ScenarioOutcome.Rejected && scenario.Expect["errors"] is ScenarioList errors)
                    {
                        foreach (var row in errors.Items.Cast<ScenarioMap>())
                        {
                            var matches = row["field"] is ScenarioScalar field ? last.Errors.Any(e => e.Field == field.Text)
                                : row["rule"] is ScenarioScalar rule && (rule.Text is "notAvailable" or "referenced"
                                    ? last.Errors.Any(e => e.Code == rule.Text)
                                    : last.FailedRules.Contains(rule.Text.Contains('.') ? rule.Text : Karu.Metamodel.Naming.PascalCase(feature) + "." + rule.Text, StringComparer.Ordinal));
                            if (!matches) problems.Add(new(ScenarioLocation.At(row.Source), "an actual refusal matching " + ScenarioText.Format(row), Actual(last)));
                        }
                    }
                    problems.AddRange(new ScenarioExpectations(context).Check(feature));
                }
            }
            catch (ScenarioFailure error) { phase = error.Phase; last = last with { Outcome = ScenarioOutcome.UnexpectedFailure }; problems.Add(error.Problem); }
            catch { last = last with { Outcome = ScenarioOutcome.UnexpectedFailure }; problems.Add(new(ScenarioLocation.At(scenario.Source), "successful " + phase.ToString().ToLowerInvariant(), "Scenario execution failed; internal details are suppressed.")); }
            finally
            {
                try { context?.Dispose(); }
                catch (ScenarioFailure error) { phase = ScenarioPhase.Cleanup; problems.Add(error.Problem); }
                catch { phase = ScenarioPhase.Cleanup; problems.Add(new(ScenarioLocation.At(scenario.Source), "released scenario resources", "Scenario cleanup failed.")); }
            }
            results.Add(new(scenario.Name, ScenarioLocation.At(scenario.Source), problems.Count == 0, phase, last.Outcome, last.Errors, problems.AsReadOnly()));
        }
        return results.AsReadOnly();
    }

    static string Actual(ScenarioStepResult result) => result.Outcome + (result.Errors.Count == 0 ? "" : "; errors: " + JsonSerializer.Serialize(result.Errors)) +
        (result.FailedRules.Count == 0 ? "" : "; rules: " + JsonSerializer.Serialize(result.FailedRules));
}
