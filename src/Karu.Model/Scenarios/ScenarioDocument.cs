using Karu.Model.Yaml;

namespace Karu.Model.Scenarios;

/// <summary>Scenario data stays outside the application, presentation and infrastructure models.
/// Collections are read-only snapshots; source nodes are retained only for contextual diagnostics.</summary>
public sealed record ScenarioSuite(string Path, IReadOnlyList<ScenarioCase> Cases);

public sealed record ScenarioCase(string Name, YMap Source, ScenarioScalar? Now,
    ScenarioMap Given, IReadOnlyList<ScenarioStep> Steps, ScenarioMap Expect);

public enum ScenarioAction { Command, Create, Update, Delete, Approve, Reject }
public enum ScenarioScalarKind { String, Integer, Number, Boolean, Null }

public sealed record ScenarioIdentity(YMap Source, ScenarioScalar? User, ScenarioScalar? Role);

/// <summary>Values is command input or CRUD set; omitted input is empty. Selector is on/update/delete/record.
/// Comment defaults to the empty string required by ApprovalDecisionService, never null.</summary>
public sealed record ScenarioStep(ScenarioAction Action, YMap Source, ScenarioIdentity Identity,
    ScenarioScalar? Entity, ScenarioScalar? Command, ScenarioScalar? Selector, ScenarioScalar? ApprovalStep,
    ScenarioMap Values, string Comment);

public abstract record ScenarioValue(YNode Source);

/// <summary>Text, quoting and tag survive without numeric rounding or date inference.
/// Consumers convert Text using the resolved model field, not a JSON floating-point approximation.</summary>
public sealed record ScenarioScalar(YScalar Node, ScenarioScalarKind Kind) : ScenarioValue(Node)
{
    public string Text => Node.Value;
}

public sealed record ScenarioEntry(YScalar Key, ScenarioValue Value);
public sealed record ScenarioMap(YMap Node, IReadOnlyList<ScenarioEntry> Entries) : ScenarioValue(Node)
{
    public ScenarioValue? this[string key] => Entries.FirstOrDefault(e => e.Key.Value == key)?.Value;
}
public sealed record ScenarioList(YSeq Node, IReadOnlyList<ScenarioValue> Items) : ScenarioValue(Node);
