namespace Karu.Tools.Tests;

/// <summary>A fact that is skipped, with a message, when <c>web/node_modules</c> is absent (xunit 2.9.3 has no Assert.Skip).</summary>
public sealed class NodeModulesFactAttribute : FactAttribute
{
    public NodeModulesFactAttribute()
    {
        if (!Directory.Exists(Path.Combine(ToolRunner.Repository(), "web", "node_modules")))
            Skip = "web/node_modules is absent; run 'npm ci' in web/ to run the repository licence check.";
    }
}
