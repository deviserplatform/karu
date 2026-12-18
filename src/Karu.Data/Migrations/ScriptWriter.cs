using System.Text;
using System.Text.RegularExpressions;
using Karu.Data.Dialect;

namespace Karu.Data.Migrations;

public sealed record GeneratedScript(string FileName, string Content);

/// <param name="Review">Values a reviewer must supply before <c>karu migrate</c>, copied from the diff
/// (<c>Catalogue.Product.category: enum to ref</c>); empty without a script.</param>
/// <param name="Warnings">Dropped fields and possible renames (add-alter-migrations D9), copied from the diff; empty
/// without a script.</param>
public sealed record ScriptPlan(GeneratedScript? Script, IReadOnlyList<string> Unsupported, IReadOnlyList<string> Review,
    IReadOnlyList<string> Warnings)
{
    public bool NoChanges => Script is null && Unsupported.Count == 0;
}

/// <summary>The next script of one declared dialect: written to <paramref name="DialectDir"/> (migrations/&lt;dialect&gt;).</summary>
public sealed record DialectScript(string Dialect, string DialectDir, GeneratedScript Script);

/// <summary>
/// Outcome of <see cref="ScriptWriter.PlanAll"/>. <see cref="Misaligned"/> non-empty: the dialect folders hold different
/// script names, nothing may be written and <see cref="AlignmentMessage"/> is the operator text. Otherwise
/// <see cref="Unsupported"/> as in <see cref="ScriptPlan"/>, or one script per declared dialect (same number and name).
/// </summary>
/// <param name="Misaligned">One line per dialect missing scripts: <c>postgresql: 0001_create_catalogue.sql</c>.</param>
/// <param name="Review">As in <see cref="ScriptPlan"/>: shared by every dialect's script.</param>
/// <param name="Warnings">As in <see cref="ScriptPlan"/>.</param>
public sealed record MultiScriptPlan(IReadOnlyList<DialectScript> Scripts, IReadOnlyList<string> Unsupported, IReadOnlyList<string> Misaligned,
    IReadOnlyList<string> Review, IReadOnlyList<string> Warnings)
{
    public bool NoChanges => Scripts.Count == 0 && Unsupported.Count == 0 && Misaligned.Count == 0;

    /// <summary>Null when aligned; else the refusal naming the missing scripts per dialect.</summary>
    public string? AlignmentMessage => Misaligned.Count == 0 ? null :
        "The migration folders of the declared dialects do not hold the same scripts; missing per dialect:\n" +
        string.Concat(Misaligned.Select(m => $"  {m}\n")) +
        "Regenerate the migrations for all declared dialects (delete the migrations folder and run `karu migrations add`), then recreate each database of this application and run `karu migrate`: the regenerated scripts do not match the journal of an existing database. To keep a database that holds data, remove the new data source from infra/datasources.yaml instead. If a script was deleted from one folder, restore it from version control.";
}

public static partial class ScriptWriter
{
    [GeneratedRegex("^[a-z][a-z0-9_]*$")]
    private static partial Regex NameRegex();

    /// <summary>Diffs the snapshots and renders the next script with the provider's DDL. Writes nothing.</summary>
    public static ScriptPlan Plan(IDialectProvider provider, string dialectDir, ModelSnapshot old, ModelSnapshot @new, string? name = null)
    {
        var diff = SnapshotDiff.Compare(old, @new);
        if (diff.Unsupported.Count > 0) return new(null, diff.Unsupported, [], []);
        if (diff.Operations.Count == 0) return new(null, [], [], []);

        name ??= DefaultName(diff.NewEntities, diff.AlteredEntities);
        if (!NameRegex().IsMatch(name)) throw new ArgumentException($"Invalid migration name '{name}': use lower-case letters, digits and underscores");

        var number = ScriptFiles.List(dialectDir).Select(s => s.Number).DefaultIfEmpty(0).Max() + 1;
        return new(new GeneratedScript($"{number:D4}_{name}.sql", Render(provider, diff)), [], diff.Review, diff.Warnings);
    }

    /// <summary>
    /// Design D7: checks that every declared dialect's folder (<paramref name="migrationsDir"/>/&lt;provider.Name&gt;; a missing
    /// folder holds none) has the same script names, then diffs once and renders one script per provider, in the given
    /// order, numbered max over all those folders + 1. Duplicate dialects are planned once. Writes nothing.
    /// </summary>
    public static MultiScriptPlan PlanAll(IReadOnlyList<IDialectProvider> providers, string migrationsDir,
        ModelSnapshot old, ModelSnapshot @new, string? name = null)
    {
        var distinct = providers.DistinctBy(p => p.Name, StringComparer.Ordinal).ToList();
        var folders = distinct.Select(p => (Provider: p, Dir: Path.Combine(migrationsDir, p.Name), Scripts: ScriptFiles.List(Path.Combine(migrationsDir, p.Name)))).ToList();

        var all = folders.SelectMany(f => f.Scripts.Select(s => s.Name)).ToHashSet(StringComparer.Ordinal);
        var misaligned = new List<string>();
        foreach (var f in folders)
        {
            var have = f.Scripts.Select(s => s.Name).ToHashSet(StringComparer.Ordinal);
            var missing = all.Where(n => !have.Contains(n)).Order(StringComparer.Ordinal).ToList();
            if (missing.Count > 0) misaligned.Add($"{f.Provider.Name}: {string.Join(", ", missing)}");
        }
        if (misaligned.Count > 0) return new([], [], misaligned, [], []);

        var diff = SnapshotDiff.Compare(old, @new);
        if (diff.Unsupported.Count > 0) return new([], diff.Unsupported, [], [], []);
        if (diff.Operations.Count == 0) return new([], [], [], [], []);

        name ??= DefaultName(diff.NewEntities, diff.AlteredEntities);
        if (!NameRegex().IsMatch(name)) throw new ArgumentException($"Invalid migration name '{name}': use lower-case letters, digits and underscores");
        var number = folders.SelectMany(f => f.Scripts).Select(s => s.Number).DefaultIfEmpty(0).Max() + 1;
        return new([.. folders.Select(f => new DialectScript(f.Provider.Name, f.Dir,
            new GeneratedScript($"{number:D4}_{name}.sql", Render(f.Provider, diff))))], [], [], diff.Review, diff.Warnings);
    }

    private static string Render(IDialectProvider provider, SnapshotDiffResult diff) =>
        new StringBuilder()
            .Append(Header(diff.NewEntities, diff.AlteredEntities)).Append("\n\n")
            .Append(string.Join("\n\n", diff.Operations.Select(provider.Ddl.Render)))
            .Append('\n').ToString();

    /// <summary>Design D6: the first line of a script, without its line break.
    /// <c>-- Generated by karu migrations add from model diff: create A, B</c> (create-only, unchanged),
    /// <c>... diff: create A; alter B, C</c>, or <c>... diff: alter B</c>.</summary>
    public static string Header(IReadOnlyList<string> newEntities, IReadOnlyList<string> alteredEntities)
    {
        var parts = new List<string>();
        if (newEntities.Count > 0 || alteredEntities.Count == 0) parts.Add("create " + string.Join(", ", newEntities));
        if (alteredEntities.Count > 0) parts.Add("alter " + string.Join(", ", alteredEntities));
        return "-- Generated by karu migrations add from model diff: " + string.Join("; ", parts);
    }

    /// <summary>create_product, or create_a_and_b for several entities in one script.</summary>
    public static string DefaultName(IEnumerable<string> qualifiedEntities) => DefaultName(qualifiedEntities, []);

    /// <summary>Design D6: <c>create_a_and_b</c>, <c>alter_a_and_b</c>, or <c>create_a_and_alter_b</c>; entity names in
    /// snake case without the feature, in the diff's order.</summary>
    public static string DefaultName(IEnumerable<string> newEntities, IEnumerable<string> alteredEntities)
    {
        static string Names(IEnumerable<string> qualified) =>
            string.Join("_and_", qualified.Select(q => Karu.Metamodel.Naming.SnakeCase(q[(q.LastIndexOf('.') + 1)..])));
        var (created, altered) = (newEntities.ToList(), alteredEntities.ToList());
        var parts = new List<string>();
        if (created.Count > 0 || altered.Count == 0) parts.Add("create_" + Names(created));
        if (altered.Count > 0) parts.Add("alter_" + Names(altered));
        return string.Join("_and_", parts);
    }

    /// <summary>Writes the script (LF, UTF-8 without BOM) and returns its path.</summary>
    public static string Write(string dialectDir, GeneratedScript script)
    {
        Directory.CreateDirectory(dialectDir);
        var path = Path.Combine(dialectDir, script.FileName);
        File.WriteAllText(path, script.Content, new UTF8Encoding(false));
        return path;
    }

    public static string WriteSnapshot(string snapshotPath, ModelSnapshot snapshot)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(snapshotPath))!);
        File.WriteAllText(snapshotPath, snapshot.ToJson(), new UTF8Encoding(false));
        return snapshotPath;
    }
}
