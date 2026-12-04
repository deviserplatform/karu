using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

/// <summary>One entity entry of a storage file, read leniently: the storage rules and the write rules both start from it. The
/// entry's entity is null when the feature declares no such entity (KARU715 reports that).</summary>
sealed record StorageEntry(FeatureSymbols Feature, YamlFile File, YScalar Key, YMap Body, EntitySymbol? Entity)
{
    public string Name => Key.Value;
    public string? Text(string key) => (Body[key] as YScalar)?.Value;
    public bool Mapped => Text("mode") == "mapped";
    public bool ReadOnly => Mapped && string.Equals(Text("readOnly"), "true", StringComparison.OrdinalIgnoreCase);
    /// <summary>Mapped, no soft delete and no <c>delete: hard</c>: deletes are refused.</summary>
    public bool DeleteDisabled => Mapped && Body["softDelete"] == null && Text("delete") != "hard";
    public string FileName => System.IO.Path.GetFileName(File.Path);
}

static class StorageEntries
{
    /// <summary>The file has structural errors, except KARU205 (a name that misses the schema's name pattern): the name rule
    /// KARU717 reports those with the reason (a dot, for example), so the rules still run on such a file.</summary>
    static bool StructuralErrors(string file, List<Diagnostic> diags) =>
        diags.Any(d => d.Severity == Severity.Error && d.File == file && d.Code != Codes.BadPattern
            && (d.Code.StartsWith("KARU1", StringComparison.Ordinal) || d.Code.StartsWith("KARU2", StringComparison.Ordinal)));

    /// <summary>The entries of every storage file that belongs to a feature of the model, skipping files (and features) with
    /// structural errors, in file order.</summary>
    public static List<StorageEntry> Read(LoadedModel model, SymbolTable table, List<Diagnostic> diags)
    {
        var found = new List<StorageEntry>();
        foreach (var file in model.Storage)
        {
            if (file.Root is not YMap root || root["entities"] is not YMap entities) continue;
            if (StructuralErrors(file.Path, diags)) continue;
            var name = System.IO.Path.GetFileNameWithoutExtension(file.Path);
            var index = model.Features.FindIndex(f => f.Folder == name);
            if (index < 0 || model.Features[index].App is not { } app || CommandRules.HasStructuralErrors(app.Path, diags)) continue;
            var feature = table.Features[index];
            if (feature.Incomplete) continue;
            foreach (var (key, node) in entities.Entries)
                if (node is YMap body)
                    found.Add(new StorageEntry(feature, file, key, body, feature.Entities.GetValueOrDefault(key.Value)));
        }
        return found;
    }
}
