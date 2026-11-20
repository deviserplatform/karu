using Karu.Model.Yaml;

namespace Karu.Scenarios;

public sealed record ScenarioLocation(string File, int Line, int Column)
{
    public static ScenarioLocation At(YNode node) => new(node.File, node.Line, node.Col);
}
