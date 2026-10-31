namespace Karu.Validator;

public static class ModelValidator
{
    public const int SupportedSchemaVersion = 1;
    static SchemaCheck? _schemas;

    /// <summary>Validate an app folder. Paths in diagnostics are relative to <paramref name="displayBase"/>.</summary>
    public static List<Diagnostic> Validate(string folder, string? displayBase = null, string? schemaDir = null)
    {
        folder = Path.GetFullPath(folder);
        displayBase ??= Environment.CurrentDirectory;
        var schemas = schemaDir != null ? new SchemaCheck(schemaDir) : (_schemas ??= new SchemaCheck(SchemaCheck.DefaultSchemaDir()));
        var diags = new List<Diagnostic>();
        string Show(string p) => Path.GetRelativePath(displayBase, p).Replace('\\', '/');

        var model = new Model();
        var manifestPath = Path.Combine(folder, "app.yaml");
        if (!File.Exists(manifestPath))
        {
            diags.Add(Diagnostic.FileError(Show(folder), "KARU603", "the app folder has no app.yaml manifest"));
            return Sort(diags);
        }

        // 1. Manifest and schema version first: an unknown version means the rest cannot be checked with these schemas.
        var manifest = YamlTreeLoader.Load(manifestPath, Show(manifestPath), diags);
        model.Manifest = manifest;
        var manifestDiags = schemas.Validate(manifest, "manifest").ToList();
        var root = manifest.Root as YMap;
        var versionKey = root?.KeyOf("schemaVersion");
        var version = root?["schemaVersion"] as YScalar;
        if (manifest.Root != null)
        {
            if (versionKey == null)
            {
                diags.Add(Diagnostic.FileError(manifest.Path, "KARU603",
                    $"app.yaml has no schemaVersion. Add 'schemaVersion: {SupportedSchemaVersion}' as the first line"));
                return Sort(diags);
            }
            if (version is { IsPlain: false } && version.Value == SupportedSchemaVersion.ToString())
            {
                diags.Add(Diagnostic.Error(version, "KARU603",
                    $"schemaVersion must be the number {SupportedSchemaVersion}, not the text \"{version.Value}\"; remove the quotes"));
                return Sort(diags);
            }
            if (version == null || version.Value != SupportedSchemaVersion.ToString() || !version.IsPlain)
            {
                diags.Add(Diagnostic.Error((YNode?)version ?? versionKey, "KARU603",
                    $"schemaVersion '{version?.Value}' is not supported; this validator reads schemaVersion {SupportedSchemaVersion}"));
                return Sort(diags);
            }
        }
        diags.AddRange(manifestDiags);

        // 2. Features listed in the manifest, laid out as ADR-0001: features/<name>/<name>.app.yaml and <name>.ui.yaml.
        var listed = new List<YScalar>();
        var seen = new HashSet<string>();
        foreach (var item in (root?["features"] as YSeq)?.Items ?? [])
        {
            if (item is not YScalar s) continue;
            if (!seen.Add(s.Value))
            {
                diags.Add(Diagnostic.Error(s, "KARU503", $"feature '{s.Value}' is listed twice in app.yaml"));
                continue;
            }
            listed.Add(s);
        }
        foreach (var r in ((root?["roles"] as YSeq)?.Items ?? []).OfType<YScalar>()) model.Roles.Add(r.Value);

        var featuresDir = Path.Combine(folder, "features");
        foreach (var s in listed)
        {
            var dir = Path.Combine(featuresDir, s.Value);
            if (!Directory.Exists(dir))
            {
                diags.Add(Diagnostic.Error(s, "KARU601", $"feature '{s.Value}' is listed in app.yaml, but there is no folder features/{s.Value}"));
                continue;
            }
            var f = new Feature { Folder = s.Value, Name = char.ToUpperInvariant(s.Value[0]) + s.Value[1..] };
            foreach (var file in Directory.GetFiles(dir).OrderBy(x => x, StringComparer.Ordinal))
            {
                var name = Path.GetFileName(file);
                if (name == $"{s.Value}.app.yaml")
                {
                    f.App = YamlTreeLoader.Load(file, Show(file), diags);
                    diags.AddRange(schemas.Validate(f.App, "app"));
                }
                else if (name == $"{s.Value}.ui.yaml")
                {
                    f.Ui = YamlTreeLoader.Load(file, Show(file), diags);
                    diags.AddRange(schemas.Validate(f.Ui, "ui"));
                }
                else if (name.EndsWith(".yaml") || name.EndsWith(".yml"))
                    diags.Add(Diagnostic.FileWarning(Show(file), "KARU604",
                        $"'{name}' is ignored: a feature folder holds {s.Value}.app.yaml and {s.Value}.ui.yaml only"));
            }
            if (f.App == null && f.Ui == null)
                diags.Add(Diagnostic.Error(s, "KARU601", $"feature folder features/{s.Value} has no {s.Value}.app.yaml"));
            model.Features.Add(f);
        }
        if (Directory.Exists(featuresDir))
            foreach (var d in Directory.GetDirectories(featuresDir).OrderBy(x => x, StringComparer.Ordinal))
                if (!seen.Contains(Path.GetFileName(d)))
                    diags.Add(Diagnostic.FileWarning(Show(d), "KARU602",
                        $"folder features/{Path.GetFileName(d)} is not listed under 'features' in app.yaml, so it is ignored"));

        // 3. Cross-file rules.
        new ModelRules(model, diags).Run();
        return Sort(diags);
    }

    static List<Diagnostic> Sort(List<Diagnostic> d) =>
        d.Distinct().OrderBy(x => x.File, StringComparer.Ordinal).ThenBy(x => x.Line).ThenBy(x => x.Col).ThenBy(x => x.Code).ToList();
}
