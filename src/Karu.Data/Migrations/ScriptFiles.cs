using System.Text.RegularExpressions;

namespace Karu.Data.Migrations;

public sealed record ScriptFile(int Number, string Name, string Path);

public static partial class ScriptFiles
{
    [GeneratedRegex(@"^(\d{4,})_[a-z][a-z0-9_]*\.sql$")]
    private static partial Regex Pattern();

    /// <summary>Numbered .sql scripts of one dialect folder in numeric order; a missing folder is empty.</summary>
    public static IReadOnlyList<ScriptFile> List(string dialectDir)
    {
        if (!Directory.Exists(dialectDir)) return [];
        return [.. Directory.EnumerateFiles(dialectDir, "*.sql")
            .Select(p => (Path: p, Match: Pattern().Match(System.IO.Path.GetFileName(p))))
            .Where(x => x.Match.Success)
            .Select(x => new ScriptFile(int.Parse(x.Match.Groups[1].Value), System.IO.Path.GetFileName(x.Path), x.Path))
            .OrderBy(s => s.Number).ThenBy(s => s.Name, StringComparer.Ordinal)];
    }
}
