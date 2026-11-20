namespace Karu.Scenarios;

public static class ScenarioReporter
{
    public static void Write(IReadOnlyList<ScenarioResult> results, TextWriter output)
    {
        foreach (var result in results)
        {
            var location = result.Passed || result.Mismatches.Count == 0 ? result.Location : result.Mismatches[0].Location;
            output.WriteLine($"{(result.Passed ? "PASS" : "FAIL")} {Safe(location.File)}:{location.Line} {Safe(result.Name)}");
            foreach (var problem in result.Mismatches)
            {
                output.WriteLine($"  {Safe(problem.Location.File)}:{problem.Location.Line}");
                output.WriteLine("    expected: " + Safe(problem.Expected));
                output.WriteLine("    actual: " + Safe(problem.Actual));
            }
        }
        output.WriteLine($"{results.Count} scenario(s), {results.Count(r => r.Passed)} passed, {results.Count(r => !r.Passed)} failed");
    }

    static string Safe(string value) => string.Concat(value.Select(c => char.IsControl(c) ? c switch
    { '\n' => "\\n", '\r' => "\\r", '\t' => "\\t", _ => "\\u" + ((int)c).ToString("x4", System.Globalization.CultureInfo.InvariantCulture) } : c.ToString()));
}
