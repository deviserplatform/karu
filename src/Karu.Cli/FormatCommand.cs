using System.Text;
using System.Text.Json;
using Karu.Data.Migrations;
using Karu.Data.Providers;
using Karu.Model;
using Karu.Model.Diagnostics;
using Karu.Model.Format;
using Karu.Model.Yaml;
using Karu.Ui;

namespace Karu.Cli;

/// <summary><c>karu fmt &lt;folder&gt;</c> and <c>karu fmt --check &lt;folder&gt;</c> (add-model-format). Formats every
/// model file the loader reads (design D6) in the model style. Before writing, the formatted files are loaded from a
/// scratch copy of the model and compared with the model as it is (design D4): each file's tree after type expansion,
/// the warnings, the metamodel, the UI model and the migration snapshot. Any difference, or a model that does not
/// load, writes nothing.</summary>
static class FormatCommand
{
    static readonly UTF8Encoding Utf8 = new(false);

    public static int Run(string folder, bool check, TextWriter stdout, TextWriter stderr)
    {
        var root = Path.GetFullPath(folder);
        var before = ModelLoader.Load(root, DataSources.Known);
        if (before.HasErrors)
        {
            foreach (var d in before.Diagnostics.Where(d => d.Severity == Severity.Error)) stderr.WriteLine(d);
            stderr.WriteLine("model has errors; fix them (see karu validate) first; nothing was formatted");
            return 1;
        }

        var changed = new List<(string Path, string Text)>();
        var files = Files(before).ToList();
        foreach (var (path, kind) in files)
        {
            var text = File.ReadAllText(Path.Combine(root, path));
            string formatted;
            try { formatted = ModelFormatter.Format(text, kind); }
            catch (ModelFormatException e)
            {
                stderr.WriteLine($"{path}:{e.Line}:{e.Col}: error: {e.Message}; nothing was formatted");
                return 1;
            }
            if (formatted != text) changed.Add((path, formatted));
        }

        if (check)
        {
            foreach (var (path, _) in changed) stdout.WriteLine(path);
            if (changed.Count == 0) stdout.WriteLine($"all {files.Count} model files are formatted");
            else stderr.WriteLine($"{changed.Count} of {files.Count} model files are not formatted; run karu fmt");
            return changed.Count == 0 ? 0 : 1;
        }
        if (changed.Count == 0)
        {
            stdout.WriteLine($"all {files.Count} model files are formatted");
            return 0;
        }

        if (Difference(root, before, changed) is { } difference)
        {
            stderr.WriteLine($"karu fmt would change the model: {difference}; nothing was written");
            return 1;
        }
        foreach (var (path, text) in changed)
        {
            File.WriteAllText(Path.Combine(root, path), text, Utf8);
            stdout.WriteLine("formatted " + path);
        }
        return 0;
    }

    /// <summary>The files of design D6 that the loader read, with their kinds, in a stable order.</summary>
    static IEnumerable<(string Path, ModelFileKind Kind)> Files(LoadedModel model)
    {
        IEnumerable<YamlFile?> all = [model.Manifest, .. model.Features.SelectMany(f => new[] { f.App, f.Ui, f.Scenarios }),
            model.Datasources, model.Identity, model.Notifications, model.Connectors, model.Jobs, .. model.Storage];
        foreach (var file in all.OfType<YamlFile>().OrderBy(f => f.Path, StringComparer.Ordinal))
            if (ModelFormatter.KindOf(file.Path) is { } kind) yield return (file.Path, kind);
    }

    /// <summary>Loads the formatted files from a scratch copy of the model and names the first difference, or null.</summary>
    static string? Difference(string root, LoadedModel before, List<(string Path, string Text)> changed)
    {
        var scratch = Path.Combine(Path.GetTempPath(), "karu-fmt-" + Guid.NewGuid().ToString("N"));
        try
        {
            File.Copy(Path.Combine(root, "app.yaml"), Path.Combine(Directory.CreateDirectory(scratch).FullName, "app.yaml"));
            foreach (var dir in new[] { "features", "infra", "themes" }) Copy(Path.Combine(root, dir), Path.Combine(scratch, dir));
            foreach (var (path, text) in changed) File.WriteAllText(Path.Combine(scratch, path), text, Utf8);
            var after = ModelLoader.Load(scratch, DataSources.Known);
            if (after.HasErrors) return "it no longer loads (" + after.Diagnostics.First(d => d.Severity == Severity.Error) + ")";

            // Each file first, so the report names the file.
            var trees = Trees(after);
            foreach (var (path, tree) in Trees(before))
                if (!trees.TryGetValue(path, out var formatted) || formatted != tree) return path + " reads differently";
            static IEnumerable<string> Warnings(LoadedModel m) =>
                m.Diagnostics.Select(d => $"{d.File} {d.Severity} {d.Code}").Order(StringComparer.Ordinal);
            if (!Warnings(before).SequenceEqual(Warnings(after))) return "the warnings differ";

            var was = MetamodelBuilder.Build(before);
            var now = MetamodelBuilder.Build(after);
            if (was.Model is null || now.Model is null) return "the metamodel cannot be built";
            if (Json(was.Model) != Json(now.Model)) return "the metamodel differs";
            if (Json(was.Ui) != Json(now.Ui) || Json(was.Identity) != Json(now.Identity) || Json(was.Notifications) != Json(now.Notifications)
                || Json(was.Connectors) != Json(now.Connectors) || Json(was.Jobs) != Json(now.Jobs))
                return "the UI or infrastructure model differs";
            if (EffectiveUi.Compute(was.Model, was.Ui).ToJson() != EffectiveUi.Compute(now.Model, now.Ui).ToJson()) return "the UI model differs";
            if (ModelSnapshot.From(was.Model.Entities).ToJson() != ModelSnapshot.From(now.Model.Entities).ToJson()) return "the migration snapshot differs";
            return null;
        }
        finally
        {
            if (Directory.Exists(scratch)) Directory.Delete(scratch, true);
        }
    }

    static string Json<T>(T value) => JsonSerializer.Serialize(value);

    static void Copy(string from, string to)
    {
        if (!Directory.Exists(from)) return;
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (var dir in Directory.GetDirectories(from)) Copy(dir, Path.Combine(to, Path.GetFileName(dir)));
    }

    /// <summary>Every loaded file's tree as the rules saw it (after type expansion), without positions, quoting or
    /// key order within a map; key order matters for fields, and the metamodel comparison covers it.</summary>
    static Dictionary<string, string> Trees(LoadedModel model)
    {
        IEnumerable<YamlFile?> all = [model.Manifest, .. model.Features.SelectMany(f => new[] { f.App, f.Ui, f.Scenarios }),
            model.Datasources, model.Identity, model.Notifications, model.Connectors, model.Jobs, .. model.Storage];
        return all.OfType<YamlFile>().ToDictionary(f => f.Path, f => ModelFormatter.Canonical(f.Root, ModelFormatter.KindOf(f.Path) == ModelFileKind.Application));
    }

}
