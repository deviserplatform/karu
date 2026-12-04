using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

/// <summary>KARU723: writes of read-only and delete-disabled entities (add-storage-mapping design D1 item 7 and D6). For a
/// read-only entity any command <c>on</c> it, a handler <c>data.creates</c> entry naming it, a <c>create</c>, <c>update</c> or
/// <c>delete</c> permission entry and a UI page whose <c>form</c> shows it are refused; for an entity whose deletes are disabled
/// a <c>kind: delete</c> command and a <c>delete</c> permission entry are refused. Approvals and jobs run commands, so they are
/// covered by the command rule. A feature file or storage file with structural errors is skipped.</summary>
public static class StorageWriteRules
{
    public static void Check(LoadedModel model, List<Diagnostic> diags)
    {
        if (model.Storage.Count == 0) return;
        var symbols = CommandRules.Symbols(model);
        var entries = StorageEntries.Read(model, symbols, diags)
            .Where(e => e.Entity != null && (e.ReadOnly || e.DeleteDisabled))
            .GroupBy(e => e.Entity!.QualifiedName)
            .ToDictionary(g => g.Key, g => g.First());
        if (entries.Count == 0) return;

        for (var i = 0; i < model.Features.Count; i++)
        {
            var feature = symbols.Features[i];
            if (feature.Incomplete || CommandRules.HasStructuralErrors(model.Features[i].App!.Path, diags)) continue;
            CheckCommands(feature, symbols, entries, diags);
            CheckHandlerCreates(feature, symbols, entries, diags);
            CheckPermissions(feature, entries, diags);
            if (model.Features[i].Ui is { Root: YMap ui } uiFile && !CommandRules.HasStructuralErrors(uiFile.Path, diags))
                CheckPages(feature, symbols, ui, entries, diags);
        }
    }

    static string Read(StorageEntry e) => $"'{e.Name}' is read-only in infra/storage/{e.FileName}";
    static string NoDelete(StorageEntry e) => $"deletes of '{e.Name}' are disabled in infra/storage/{e.FileName}";

    /// <summary>The storage entry of an entity written as <paramref name="text"/> in <paramref name="from"/> (bare names are the
    /// feature's own), when it is read-only or delete-disabled.</summary>
    static StorageEntry? Find(FeatureSymbols from, SymbolTable symbols, Dictionary<string, StorageEntry> entries, string text)
    {
        var parts = text.Split('.');
        if (parts.Length > 2) return null;
        var qualifier = parts.Length == 1 ? from.Qualifier : parts[0];
        return symbols.Find(qualifier) != null && entries.TryGetValue($"{qualifier}.{parts[^1]}", out var found) ? found : null;
    }

    static void CheckCommands(FeatureSymbols feature, SymbolTable symbols, Dictionary<string, StorageEntry> entries, List<Diagnostic> diags)
    {
        foreach (var (key, node) in (feature.App!["commands"] as YMap)?.Entries ?? [])
        {
            if (node is not YMap command || command["on"] is not YScalar on || Find(feature, symbols, entries, on.Value) is not { } entry) continue;
            if (entry.ReadOnly) diags.Add(Diagnostic.Error(key, Codes.ReadOnlyWrite, Read(entry)));
            else if ((command["kind"] as YScalar)?.Value == "delete") diags.Add(Diagnostic.Error(key, Codes.ReadOnlyWrite, NoDelete(entry)));
        }
    }

    static void CheckHandlerCreates(FeatureSymbols feature, SymbolTable symbols, Dictionary<string, StorageEntry> entries, List<Diagnostic> diags)
    {
        foreach (var (_, node) in (feature.App!["contracts"] as YMap)?.Entries ?? [])
            foreach (var item in (((node as YMap)?["data"] as YMap)?["creates"] as YSeq)?.Items.OfType<YScalar>() ?? [])
                if (Find(feature, symbols, entries, item.Value) is { ReadOnly: true } entry)
                    diags.Add(Diagnostic.Error(item, Codes.ReadOnlyWrite, Read(entry)));
    }

    static void CheckPermissions(FeatureSymbols feature, Dictionary<string, StorageEntry> entries, List<Diagnostic> diags)
    {
        foreach (var (key, node) in (feature.App!["permissions"] as YMap)?.Entries ?? [])
        {
            if (node is not YMap actions || !entries.TryGetValue($"{feature.Qualifier}.{key.Value}", out var entry)) continue;
            foreach (var action in new[] { "create", "update", "delete" })
            {
                if (actions.KeyOf(action) is not { } at) continue;
                if (entry.ReadOnly) diags.Add(Diagnostic.Error(at, Codes.ReadOnlyWrite, Read(entry)));
                else if (action == "delete" && entry.DeleteDisabled) diags.Add(Diagnostic.Error(at, Codes.ReadOnlyWrite, NoDelete(entry)));
            }
        }
    }

    /// <summary>A page whose <c>form</c> shows a read-only entity: the form is the page that writes it.</summary>
    static void CheckPages(FeatureSymbols feature, SymbolTable symbols, YMap ui, Dictionary<string, StorageEntry> entries, List<Diagnostic> diags)
    {
        foreach (var (_, node) in (ui["pages"] as YMap)?.Entries ?? [])
            if ((node as YMap)?["form"] is YMap form && form["entity"] is YScalar at
                && Find(feature, symbols, entries, at.Value) is { ReadOnly: true } entry)
                diags.Add(Diagnostic.Error(at, Codes.ReadOnlyWrite, Read(entry)));
    }
}
