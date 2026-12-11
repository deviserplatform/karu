using System.Globalization;
using System.Text.Json;
using Karu.Data.Dialect;
using Karu.Metamodel;

namespace Karu.Data.Migrations;

/// <summary>The outcome of <see cref="MigrationCheck.Check"/>: one line per difference, in report order.</summary>
public sealed record MigrationCheckResult(IReadOnlyList<string> Differences)
{
    /// <summary>True when the snapshot file, the model and every declared dialect's scripts agree.</summary>
    public bool Matches => Differences.Count == 0;
}

/// <summary>
/// <c>karu migrations check</c> (add-ci-and-governance D2): compares the model, <c>migrations/model-snapshot.json</c>
/// and the scripts of every declared dialect, and names each difference. Read-only: it opens no database and writes
/// nothing. Every section runs even when an earlier one found differences.
/// </summary>
public static class MigrationCheck
{
    /// <summary>The hint that closes section 2 when the model differs from the snapshot.</summary>
    public const string AddHint = "run karu migrations add <folder> to write the migration and snapshot";

    /// <summary>Runs the four sections: snapshot file, model against snapshot, dialect alignment by number, placeholders.</summary>
    /// <param name="declared">One provider per declared dialect; only <c>Name</c> is read.</param>
    /// <param name="migrationsDir">The model folder's <c>migrations</c> folder; it need not exist.</param>
    /// <param name="current">The snapshot computed from the validated model.</param>
    public static MigrationCheckResult Check(IReadOnlyList<IDialectProvider> declared, string migrationsDir, ModelSnapshot current)
    {
        ArgumentNullException.ThrowIfNull(declared);
        ArgumentNullException.ThrowIfNull(migrationsDir);
        ArgumentNullException.ThrowIfNull(current);
        var lines = new List<string>();
        var snapshotPath = Path.Combine(migrationsDir, ModelSnapshot.FileName);

        // 1. Snapshot file.
        var stored = File.Exists(snapshotPath) ? File.ReadAllText(snapshotPath).Replace("\r\n", "\n") : null;
        ModelSnapshot? old = ModelSnapshot.Empty;
        if (stored is not null)
        {
            try { old = ModelSnapshot.Parse(stored); }
            catch (SnapshotFormatException e) { old = null; lines.Add(e.Message); }
            catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
            {
                old = null;
                lines.Add($"migrations/{ModelSnapshot.FileName} is not a valid snapshot: {e.Message}");
            }
        }

        // 2. Model against snapshot.
        if (old is not null)
        {
            var model = CompareSnapshots(old, current);
            if (model.Count > 0)
            {
                lines.AddRange(model);
                lines.Add(AddHint);
            }
            else if ((stored ?? ModelSnapshot.Empty.ToJson()) != current.ToJson())
                lines.Add($"migrations/{ModelSnapshot.FileName} is not in the form karu migrations add writes (order or formatting); regenerate it");
        }

        // 3. Dialect alignment by number.
        var dialects = declared.Select(p => p.Name).Distinct(StringComparer.Ordinal)
            .Select(name => (Name: name, Scripts: ScriptFiles.List(Path.Combine(migrationsDir, name)))).ToList();
        foreach (var number in dialects.SelectMany(d => d.Scripts).Select(s => s.Number).Distinct().Order())
        {
            var n = number.ToString("D4", CultureInfo.InvariantCulture);
            var byDialect = dialects.Select(d => (d.Name, Found: d.Scripts.Where(s => s.Number == number).ToList())).ToList();
            foreach (var (name, found) in byDialect)
            {
                if (found.Count > 1) lines.Add($"{name}: two scripts numbered {n}: {string.Join(", ", found.Select(s => s.Name))}");
                else if (found.Count == 0)
                {
                    var others = byDialect.Where(o => o.Found.Count > 0).Select(o => $"{o.Name}: {o.Found[0].Name}");
                    lines.Add($"{name}: no script numbered {n} ({string.Join("; ", others)})");
                }
            }
            var single = byDialect.Where(d => d.Found.Count == 1).ToList();
            if (single.Count > 1)
                foreach (var other in single.Skip(1))
                    if (other.Found[0].Name != single[0].Found[0].Name)
                        lines.Add($"{n}: {single[0].Name} has {single[0].Found[0].Name}, {other.Name} has {other.Found[0].Name}");
        }
        if (old is { Tables.Count: > 0 } && dialects.Count > 0 && dialects.All(d => d.Scripts.Count == 0))
            foreach (var d in dialects)
                lines.Add($"the snapshot lists tables but migrations/{d.Name}/ holds no script");

        // 4. Placeholders (add-ci-and-governance D1.1).
        foreach (var d in dialects)
            foreach (var script in d.Scripts)
            {
                var at = ReviewPlaceholder.Find(File.ReadAllText(script.Path));
                if (at.Count > 0)
                    lines.Add($"{d.Name}/{script.Name}: karu_review placeholder on line(s) {string.Join(", ", at)}; replace each call with SQL");
            }

        return new MigrationCheckResult(lines);
    }

    private static List<string> CompareSnapshots(ModelSnapshot old, ModelSnapshot current)
    {
        var lines = new List<string>();
        var oldByEntity = old.Tables.ToDictionary(t => t.Entity, StringComparer.Ordinal);
        var currentEntities = current.Tables.Select(t => t.Entity).ToHashSet(StringComparer.Ordinal);
        foreach (var table in current.Tables)
        {
            if (!oldByEntity.TryGetValue(table.Entity, out var before))
            {
                lines.Add($"{table.Entity}: entity added");
                continue;
            }
            if (before.Table != table.Table) lines.Add($"{table.Entity}: table renamed from {before.Table} to {table.Table}");
            CompareColumns(before, table, lines);
        }
        foreach (var table in old.Tables)
            if (!currentEntities.Contains(table.Entity)) lines.Add($"{table.Entity}: entity removed");
        return lines;
    }

    private static void CompareColumns(SnapshotTable before, SnapshotTable after, List<string> lines)
    {
        var entity = after.Entity;
        var oldByName = before.Columns.ToDictionary(c => c.Name, StringComparer.Ordinal);
        var newNames = after.Columns.Select(c => c.Name).ToHashSet(StringComparer.Ordinal);
        var paired = new HashSet<string>(StringComparer.Ordinal);
        var renames = new Dictionary<string, string>(StringComparer.Ordinal); // new column -> old column
        foreach (var c in after.Columns)
            if (oldByName.ContainsKey(c.Name)) paired.Add(c.Name);
        foreach (var c in after.Columns)
        {
            if (oldByName.ContainsKey(c.Name)) continue;
            foreach (var from in Candidates(after.Source, c.Name))
            {
                if (newNames.Contains(from) || paired.Contains(from) || !oldByName.ContainsKey(from)) continue;
                renames[c.Name] = from;
                paired.Add(from);
                break;
            }
        }
        foreach (var c in after.Columns)
        {
            if (renames.TryGetValue(c.Name, out var from))
            {
                lines.Add($"{entity}.{c.Name}: renamed from {from}");
                Attributes(entity, c.Name, oldByName[from], c, lines);
            }
            else if (oldByName.TryGetValue(c.Name, out var o)) Attributes(entity, c.Name, o, c, lines);
            else lines.Add($"{entity}.{c.Name}: field added");
        }
        foreach (var o in before.Columns)
            if (!paired.Contains(o.Name)) lines.Add($"{entity}.{o.Name}: field removed");
    }

    /// <summary>The old names the column may have been renamed from, by the rules of <see cref="AlterDiff"/>.</summary>
    private static IEnumerable<string> Candidates(EntityDef? source, string column)
    {
        if (source is null) yield break;
        foreach (var f in source.Fields)
        {
            if (f.ValueObject is not null)
            {
                foreach (var part in f.Parts)
                    if (f.StorageName(part) == column)
                        foreach (var c in AlterDiff.RenameCandidates(f, part)) yield return c;
            }
            else if (f.HasColumn && f.Name == column)
                foreach (var c in AlterDiff.RenameCandidates(f, null)) yield return c;
        }
    }

    private static void Attributes(string entity, string column, SnapshotColumn a, SnapshotColumn b, List<string> lines)
    {
        void Line(string attribute, string from, string to)
        {
            if (from != to) lines.Add($"{entity}.{column}: {attribute} changed from {from} to {to}");
        }
        Line("type", a.FieldType, b.FieldType);
        Line("required", Flag(a.Required), Flag(b.Required));
        Line("unique", Flag(a.Unique), Flag(b.Unique));
        Line("precision", a.Precision.ToString(CultureInfo.InvariantCulture), b.Precision.ToString(CultureInfo.InvariantCulture));
        Line("scale", a.Scale.ToString(CultureInfo.InvariantCulture), b.Scale.ToString(CultureInfo.InvariantCulture));
        Line("reference", a.References ?? "none", b.References ?? "none");
        Line("owner", Flag(a.Owner), Flag(b.Owner));
        var (oldKey, newKey) = (AlterDiff.Describe(a.Key, a.Assigned, a.Max), AlterDiff.Describe(b.Key, b.Assigned, b.Max));
        if (oldKey != newKey) lines.Add(AlterDiff.IdChange(b.FieldType == "id" ? entity : $"{entity}.{column}", oldKey, newKey));
    }

    private static string Flag(bool value) => value ? "true" : "false";
}
