using Karu.Model.Diagnostics;
using Karu.Model.Schema;
using Karu.Model.Scenarios;
using Karu.Model.Themes;
using Karu.Model.Yaml;

namespace Karu.Model;

/// <summary>One <c>&lt;File&gt;.&lt;dialect&gt;.sql</c> file of a feature folder: its path relative to the model root
/// (features/catalogue/BrandSummary.sqlite.sql) and its text, read as UTF-8 with <c>\r\n</c> normalised to <c>\n</c>.</summary>
public sealed record LoadedSqlFile(string Path, string Text);

/// <summary>A feature listed in app.yaml with its parsed application file (null when the file is missing) and its
/// parsed UI file (null when the feature has none).</summary>
public sealed record LoadedFeature(string Folder, YScalar Item, YamlFile? App)
{
    public YamlFile? Ui { get; init; }
    /// <summary>The optional positioned scenario document, separate from all production models.</summary>
    public YamlFile? Scenarios { get; init; }
    public ScenarioSuite? ScenarioSuite { get; init; }

    /// <summary>The <c>&lt;File&gt;.&lt;dialect&gt;.sql</c> files of the feature folder keyed by file name
    /// (BrandSummary.sqlite.sql). Whether a file is used is decided by the sql file rules.</summary>
    public IReadOnlyDictionary<string, LoadedSqlFile> SqlFiles { get; init; } = new Dictionary<string, LoadedSqlFile>();
}

/// <summary>The parsed files of a model folder and every diagnostic found while reading them.</summary>
public sealed class LoadedModel
{
    public required string Root { get; init; }
    public List<Diagnostic> Diagnostics { get; } = new();
    public YamlFile? Manifest { get; set; }
    public List<LoadedFeature> Features { get; } = new();
    public YamlFile? Datasources { get; set; }
    /// <summary>The parsed <c>infra/identity.yaml</c>, or null when the model has no identity file (not an error here).</summary>
    public YamlFile? Identity { get; set; }
    /// <summary>The parsed <c>infra/notifications.yaml</c>, or null when the model has no binding file (not an error).</summary>
    public YamlFile? Notifications { get; set; }
    /// <summary>The parsed <c>infra/connectors.yaml</c>, or null when the model has no binding file (not an error here;
    /// a used port without a binding is KARU708).</summary>
    public YamlFile? Connectors { get; set; }
    /// <summary>The parsed <c>infra/jobs.yaml</c>, or null when the model has no job file (not an error).</summary>
    public YamlFile? Jobs { get; set; }
    /// <summary>The parsed <c>infra/storage/*.yaml</c> files in ordinal path order (one per feature at most; empty for a model
    /// without a storage folder, which is not an error). The binding to features and entities is checked by the storage rules.</summary>
    public List<YamlFile> Storage { get; } = new();
    /// <summary>The theme the manifest selects (<c>theme:</c>), read safely and validated, or null when none is selected or it was
    /// refused (KARU607/KARU608 in <see cref="Diagnostics"/>, never a partial theme). Presentation only: not part of the application
    /// metamodel, the effective UI or migration snapshots. The runtime re-reads it per request with
    /// <see cref="ThemeFiles.Read"/> using <see cref="ThemeFile.Selection"/>.</summary>
    public ThemeFile? Theme { get; set; }
    public bool HasErrors => Diagnostics.Any(d => d.Severity == Severity.Error);
}

/// <summary>Reads a model folder: manifest and schema version first, then feature files and infrastructure files,
/// each checked against its JSON schema. Paths in diagnostics are relative to the model root.</summary>
public static class ModelLoader
{
    public const int SupportedSchemaVersion = 1;
    static readonly System.Text.RegularExpressions.Regex SqlFileName = new(@"^[A-Z][A-Za-z0-9]*\.[a-z]+\.sql$", System.Text.RegularExpressions.RegexOptions.Compiled);
    static readonly Lazy<SchemaCheck> Schemas = new(() => new SchemaCheck());

    /// <summary>Loads with one dialect's limits (null: <see cref="DialectLimits.Known"/>). Kept for single-dialect callers.</summary>
    public static LoadedModel Load(string folder, DialectLimits? limits) =>
        Load(folder, limits == null ? null : (IReadOnlyList<DialectLimits>)[limits]);

    /// <summary>Loads <paramref name="folder"/>. Decimal precision is checked against every entry of
    /// <paramref name="known"/> (default <see cref="DialectLimits.Known"/>) whose dialect infra/datasources.yaml declares.</summary>
    public static LoadedModel Load(string folder, IReadOnlyList<DialectLimits>? known = null)
    {
        folder = Path.GetFullPath(folder);
        var model = new LoadedModel { Root = folder };
        var diags = model.Diagnostics;
        string Show(string p) => Path.GetRelativePath(folder, p).Replace('\\', '/');

        var manifestPath = Path.Combine(folder, "app.yaml");
        if (!File.Exists(manifestPath))
        {
            diags.Add(Diagnostic.FileError("app.yaml", Codes.ManifestMissing, "the model folder has no app.yaml manifest"));
            return Finish(model);
        }

        // 1. Schema version first: an unknown version means the rest cannot be checked with these schemas.
        var manifest = YamlTreeLoader.Load(manifestPath, "app.yaml", diags);
        model.Manifest = manifest;
        if (manifest.Root == null) return Finish(model);
        if (manifest.Root is not YMap root)
        {
            ValidateFile(manifest, SchemaCheck.Manifest, diags);
            return Finish(model);
        }
        if (CheckSchemaVersion(root, diags)) return Finish(model);
        ValidateFile(manifest, SchemaCheck.Manifest, diags);

        // 2. Features listed in the manifest: features/<name>/<name>.app.yaml and optionally <name>.ui.yaml.
        var listed = new List<YScalar>();
        var seen = new HashSet<string>();
        foreach (var item in (root["features"] as YSeq)?.Items ?? [])
        {
            if (item is not YScalar s) continue;
            if (!seen.Add(s.Value))
            {
                diags.Add(Diagnostic.Error(s, Codes.DuplicateFeature, $"feature '{s.Value}' is listed twice in app.yaml"));
                continue;
            }
            listed.Add(s);
        }

        var featuresDir = Path.Combine(folder, "features");
        foreach (var s in listed)
        {
            var dir = Path.Combine(featuresDir, s.Value);
            if (s.Value.Length == 0 || s.Value.IndexOfAny(['/', '\\']) >= 0 || s.Value is "." or ".." || !Directory.Exists(dir))
            {
                diags.Add(Diagnostic.Error(s, Codes.FeatureMissing,
                    $"feature '{s.Value}' is listed in app.yaml, but there is no folder features/{s.Value}"));
                continue;
            }
            YamlFile? app = null, ui = null, scenarios = null;
            ScenarioSuite? suite = null;
            var sqlFiles = new Dictionary<string, LoadedSqlFile>(StringComparer.Ordinal);
            foreach (var file in Directory.GetFiles(dir).OrderBy(x => x, StringComparer.Ordinal))
            {
                var name = Path.GetFileName(file);
                if (name == $"{s.Value}.app.yaml")
                {
                    app = YamlTreeLoader.Load(file, Show(file), diags);
                    ValidateFile(app, SchemaCheck.App, diags);
                }
                else if (name == $"{s.Value}.ui.yaml")
                {
                    ui = YamlTreeLoader.Load(file, Show(file), diags);
                    ValidateFile(ui, SchemaCheck.Ui, diags);
                }
                else if (name == $"{s.Value}.scenarios.yaml")
                {
                    scenarios = YamlTreeLoader.Load(file, Show(file), diags);
                    suite = ScenarioParser.Parse(scenarios, diags);
                }
                else if (SqlFileName.IsMatch(name))
                    sqlFiles[name] = new LoadedSqlFile(Show(file), File.ReadAllText(file, new System.Text.UTF8Encoding(false)).Replace("\r\n", "\n"));
                else
                    diags.Add(Diagnostic.FileWarning(Show(file), Codes.StrayFile,
                        $"'{name}' is ignored: a feature folder holds {s.Value}.app.yaml and {s.Value}.ui.yaml only"));
            }
            if (app == null)
                diags.Add(Diagnostic.Error(s, Codes.FeatureMissing, $"feature folder features/{s.Value} has no {s.Value}.app.yaml"));
            model.Features.Add(new LoadedFeature(s.Value, s, app) { Ui = ui, Scenarios = scenarios, ScenarioSuite = suite, SqlFiles = sqlFiles });
        }
        if (Directory.Exists(featuresDir))
            foreach (var d in Directory.GetDirectories(featuresDir).OrderBy(x => x, StringComparer.Ordinal))
                if (!seen.Contains(Path.GetFileName(d)))
                    diags.Add(Diagnostic.FileWarning(Show(d), Codes.UnlistedFeature,
                        $"folder features/{Path.GetFileName(d)} is not listed under 'features' in app.yaml, so it is ignored"));

        // 3. Infrastructure.
        var dsPath = Path.Combine(folder, "infra", "datasources.yaml");
        if (!File.Exists(dsPath))
            diags.Add(Diagnostic.FileError("infra/datasources.yaml", Codes.DatasourcesMissing,
                "infra/datasources.yaml is missing; declare the default data source, e.g. default: { dialect: sqlite, file: data/app.db }"));
        else
        {
            model.Datasources = YamlTreeLoader.Load(dsPath, "infra/datasources.yaml", diags);
            ValidateFile(model.Datasources, SchemaCheck.Datasources, diags);
        }
        var identityPath = Path.Combine(folder, "infra", "identity.yaml");
        if (File.Exists(identityPath))
        {
            model.Identity = YamlTreeLoader.Load(identityPath, "infra/identity.yaml", diags);
            ValidateFile(model.Identity, SchemaCheck.Identity, diags);
        }
        var notificationsPath = Path.Combine(folder, "infra", "notifications.yaml");
        if (File.Exists(notificationsPath))
        {
            model.Notifications = YamlTreeLoader.Load(notificationsPath, "infra/notifications.yaml", diags);
            ValidateFile(model.Notifications, SchemaCheck.Notifications, diags);
        }
        var connectorsPath = Path.Combine(folder, "infra", "connectors.yaml");
        if (File.Exists(connectorsPath))
        {
            model.Connectors = YamlTreeLoader.Load(connectorsPath, "infra/connectors.yaml", diags);
            ValidateFile(model.Connectors, SchemaCheck.Connectors, diags);
        }
        var jobsPath = Path.Combine(folder, "infra", "jobs.yaml");
        if (File.Exists(jobsPath))
        {
            model.Jobs = YamlTreeLoader.Load(jobsPath, "infra/jobs.yaml", diags);
            ValidateFile(model.Jobs, SchemaCheck.Jobs, diags);
        }

        // 3a. Storage mapping: infra/storage/<feature>.yaml (add-storage-mapping design D3). Subfolders are ignored.
        var storageDir = Path.Combine(folder, "infra", "storage");
        if (Directory.Exists(storageDir))
            foreach (var file in Directory.GetFiles(storageDir).OrderBy(x => x, StringComparer.Ordinal))
            {
                if (!file.EndsWith(".yaml", StringComparison.Ordinal))
                {
                    diags.Add(Diagnostic.FileWarning(Show(file), Codes.StrayFile,
                        $"'{Path.GetFileName(file)}' is ignored: infra/storage holds one <feature>.yaml file per feature"));
                    continue;
                }
                var storage = YamlTreeLoader.Load(file, Show(file), diags);
                ValidateFile(storage, SchemaCheck.Storage, diags);
                model.Storage.Add(storage);
            }

        // 3b. The selected theme: only after the version and schema checks, and only for a well-formed manifest value.
        LoadTheme(model, root);

        // 4. Rules the schemas cannot express.
        Rules.ModelRules.Apply(model, known ?? DialectLimits.Known);
        return Finish(model);
    }

    static void LoadTheme(LoadedModel model, YMap root)
    {
        if (root["theme"] is not YScalar value) return;
        var diags = model.Diagnostics;
        // A theme value the schema (or the YAML reader) already refused gets no path diagnostic on top.
        if (diags.Any(d => d.File == value.File && d.Severity == Severity.Error
                && (d.Code is Codes.AnchorOrMerge or Codes.KeyNotName || d.Line == value.Line && d.Col == value.Col))) return;
        if (!ThemeFiles.IsValidName(value.Value))
        {
            // Only reachable when the schema regex accepted the text (a trailing line feed); never reach the file system with it.
            diags.Add(Diagnostic.Error(value, Codes.BadPattern,
                $"'{value.Value.TrimEnd('\n')}' does not match the required pattern ^[a-z][a-z0-9-]*$ in 'theme'"));
            return;
        }

        var read = ThemeFiles.Read(model.Root, new ThemeSelection(value.Value, value.File, value.Line, value.Col));
        if (read.Succeeded) model.Theme = read.Theme;
        else diags.AddRange(read.Diagnostics);
    }

    /// <summary>Schema-validates a file unless YAML-level errors (anchors, aliases) already make its content unreliable.</summary>
    static void ValidateFile(YamlFile file, string schema, List<Diagnostic> diags)
    {
        if (diags.Any(d => d.File == file.Path && d.Severity == Severity.Error && d.Code is Codes.AnchorOrMerge or Codes.KeyNotName)) return;
        diags.AddRange(Schemas.Value.Validate(file, schema));
    }

    /// <summary>Returns true (after adding exactly one error) when the version cannot be read.</summary>
    static bool CheckSchemaVersion(YMap root, List<Diagnostic> diags)
    {
        var key = root.KeyOf("schemaVersion");
        if (key == null)
        {
            diags.Add(Diagnostic.FileError("app.yaml", Codes.SchemaVersion,
                $"app.yaml has no schemaVersion. Add 'schemaVersion: {SupportedSchemaVersion}' as the first line"));
            return true;
        }
        var version = root["schemaVersion"] as YScalar;
        if (version is { IsPlain: false } && version.Value == SupportedSchemaVersion.ToString())
        {
            diags.Add(Diagnostic.Error(version, Codes.SchemaVersion,
                $"schemaVersion must be the number {SupportedSchemaVersion}, not the text \"{version.Value}\"; write {SupportedSchemaVersion} without quotes"));
            return true;
        }
        if (version == null || !version.IsPlain || version.Value != SupportedSchemaVersion.ToString())
        {
            diags.Add(Diagnostic.Error((YNode?)version ?? key, Codes.SchemaVersion,
                $"schemaVersion '{version?.Value}' is not supported; this platform reads schemaVersion {SupportedSchemaVersion}"));
            return true;
        }
        return false;
    }

    static LoadedModel Finish(LoadedModel model)
    {
        var sorted = model.Diagnostics.Distinct()
            .OrderBy(x => x.File, StringComparer.Ordinal).ThenBy(x => x.Line).ThenBy(x => x.Col).ThenBy(x => x.Code, StringComparer.Ordinal)
            .ToList();
        model.Diagnostics.Clear();
        model.Diagnostics.AddRange(sorted);
        return model;
    }
}
