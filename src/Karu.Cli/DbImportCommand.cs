using System.Text;
using System.Text.RegularExpressions;
using Karu.Data.Import;
using Karu.Data.Migrations;
using Karu.Data.Providers;
using Karu.Data.Schema;
using Karu.Model;
using Karu.Model.Format;

namespace Karu.Cli;

/// <summary>
/// <c>karu db import &lt;folder&gt; --datasource &lt;name&gt; --feature &lt;name&gt; [--schema &lt;s&gt;] [--tables &lt;glob&gt;]... [--dry-run] [--force]</c>
/// (add-db-import design D10): reads the data source's schema and writes a feature's application and storage files.
/// Never prints a connection string or a driver message.
/// </summary>
public static class DbImportCommand
{
    /// <summary>The feature folder pattern of design D3.</summary>
    static readonly Regex FeatureName = new("^[a-z][a-z0-9]*(-[a-z0-9]+)*$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    static readonly UTF8Encoding Utf8 = new(false);

    /// <param name="args">Everything after <c>db import</c>.</param>
    /// <param name="env">Environment lookup for the data source; null reads the process environment.</param>
    public static int Run(string[] args, TextWriter stdout, TextWriter stderr, Func<string, string?>? env = null)
    {
        // Step 1: options.
        string? folder = null, datasource = null, feature = null, schema = null;
        var globs = new List<string>();
        bool dryRun = false, force = false;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--datasource":
                    if (i + 1 >= args.Length || datasource is not null) return DbCommand.UsageError(stderr, "--datasource needs a data source name");
                    datasource = args[++i];
                    break;
                case "--feature":
                    if (i + 1 >= args.Length || feature is not null) return DbCommand.UsageError(stderr, "--feature needs a feature name");
                    feature = args[++i];
                    break;
                case "--schema":
                    if (i + 1 >= args.Length || schema is not null) return DbCommand.UsageError(stderr, "--schema needs a schema name");
                    schema = args[++i];
                    break;
                case "--tables":
                    if (i + 1 >= args.Length) return DbCommand.UsageError(stderr, "--tables needs a table name pattern");
                    globs.Add(args[++i]);
                    break;
                case "--dry-run": dryRun = true; break;
                case "--force": force = true; break;
                default:
                    if (folder is null && !args[i].StartsWith("--")) folder = args[i];
                    else return DbCommand.UsageError(stderr, $"unexpected argument: {args[i]}");
                    break;
            }
        }
        if (folder is null) return DbCommand.UsageError(stderr, "db import needs a model folder");
        if (datasource is null) return DbCommand.UsageError(stderr, "db import needs --datasource <name>");
        if (feature is null) return DbCommand.UsageError(stderr, "db import needs --feature <name>");
        if (!FeatureName.IsMatch(feature))
            return DbCommand.UsageError(stderr, $"feature name '{feature}' must be a lowercase folder name: lowercase letters and digits, separated by single hyphens, starting with a letter");

        // Step 2: the folder's model.
        var root = Path.GetFullPath(folder);
        var build = MetamodelBuilder.Build(root, DataSources.Known);
        foreach (var d in build.Diagnostics.Where(d => d.Severity == Karu.Model.Diagnostics.Severity.Error)) stderr.WriteLine(d);
        if (build.HasErrors || build.Model is null)
        {
            stderr.WriteLine("model has errors; fix them (see karu validate) first");
            return 1;
        }

        // Step 3: the data source.
        var selection = DataSources.Select(build.Model, root, datasource, null, env);
        if (selection.Error is { } error)
        {
            if (error.IsUsageError) return DbCommand.UsageError(stderr, error.Message);
            stderr.WriteLine(error.Message);
            return 1;
        }
        using var active = selection.Active!;
        if (schema is not null && active.Dialect == ImportTypes.Sqlite)
            return DbCommand.UsageError(stderr, $"--schema cannot be used with data source '{active.Name}': SQLite has no schemas");
        // Opening a SQLite connection creates a missing file: import must not write.
        if (active.DatabaseFile is { } file && !File.Exists(file))
        {
            stderr.WriteLine($"Database file '{file}' does not exist; build it first.");
            return 1;
        }

        // Step 4: refuse existing files before connecting.
        var appPath = $"features/{feature}/{feature}.app.yaml";
        var storagePath = $"infra/storage/{feature}.yaml";
        if (!force)
        {
            var existing = new[] { appPath, storagePath }.Where(p => File.Exists(Path.Combine(root, p))).ToList();
            foreach (var p in existing) stderr.WriteLine($"{p} already exists; use --force to overwrite it");
            if (existing.Count > 0) return 1;
        }

        // Step 5: read the schema.
        if (!MigrationStatus.TryOpen(active.Provider, active.Name, out var connection, out _))
        {
            // The driver's message can hold the host, port or user: name only the data source.
            stderr.WriteLine($"Data source '{active.Name}' cannot be reached.");
            return 1;
        }
        DatabaseSchema read;
        using (connection)
        {
            try { read = active.Provider.Introspector.Read(connection!, new SchemaFilter(schema is null ? null : [schema], null)); }
            // Any failure, not only a driver one: its message can hold the host, port or user, so none is printed.
            catch (Exception)
            {
                stderr.WriteLine($"The schema could not be read from data source '{active.Name}'.");
                return 1;
            }
        }

        // Step 6: import.
        var result = ModelImporter.Import(read, new ImportOptions(feature, active.Dialect, schema, globs));
        if (result.Entities.Count == 0)
        {
            foreach (var d in result.Diagnostics) stdout.WriteLine(d);
            stderr.WriteLine($"no table or view was selected from data source '{active.Name}'");
            return 1;
        }

        // Step 7: format, then edit the manifest and the data sources.
        var appText = ModelFormatter.Format(result.AppText, ModelFileKind.Application);
        var storageText = ModelFormatter.Format(result.StorageText, ModelFileKind.Storage);
        var files = new List<(string Path, string Text)> { (appPath, appText), (storagePath, storageText) };
        AddEdit(files, root, "app.yaml", text => ModelEdits.AddFeature(text, feature));
        if (active.Dialect is ImportTypes.PostgreSql or ImportTypes.SqlServer)
            AddEdit(files, root, "infra/datasources.yaml", text => ModelEdits.AddPlatformSchema(text, active.Name, ModelEdits.PlatformSchemaName));

        // Step 9: build the result on a temporary copy before anything is written.
        var scratch = Path.Combine(Path.GetTempPath(), "karu-import-" + Guid.NewGuid().ToString("N"));
        try
        {
            File.Copy(Path.Combine(root, "app.yaml"), Path.Combine(Directory.CreateDirectory(scratch).FullName, "app.yaml"));
            foreach (var dir in new[] { "features", "infra", "themes" }) Copy(Path.Combine(root, dir), Path.Combine(scratch, dir));
            foreach (var (path, text) in files)
            {
                var target = Path.Combine(scratch, path);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllText(target, text, Utf8);
            }
            var checkedBuild = MetamodelBuilder.Build(scratch, DataSources.Known);
            if (checkedBuild.HasErrors || checkedBuild.Model is null)
            {
                foreach (var d in checkedBuild.Diagnostics.Where(d => d.Severity == Karu.Model.Diagnostics.Severity.Error)) stderr.WriteLine(d);
                stderr.WriteLine("the imported model has errors; nothing was written");
                return 1;
            }
        }
        finally
        {
            if (Directory.Exists(scratch)) Directory.Delete(scratch, true);
        }

        // Step 10: report, then write.
        foreach (var d in result.Diagnostics) stdout.WriteLine(d);
        if (dryRun)
        {
            foreach (var (path, text) in files)
            {
                stdout.WriteLine("--- " + path);
                stdout.Write(text);
            }
            return 0;
        }
        foreach (var (path, text) in files)
        {
            var target = Path.Combine(root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllText(target, text, Utf8);
            stdout.WriteLine("wrote " + path);
        }
        stdout.WriteLine($"imported {result.Entities.Count} of {read.Tables.Count} tables and views into feature {feature}");
        return 0;
    }

    /// <summary>Adds the edited text of an existing file to <paramref name="files"/> when the edit changes it.</summary>
    static void AddEdit(List<(string Path, string Text)> files, string root, string path, Func<string, string> edit)
    {
        var full = Path.Combine(root, path);
        if (!File.Exists(full)) return;
        var before = File.ReadAllText(full);
        var after = edit(before);
        if (!string.Equals(before, after, StringComparison.Ordinal)) files.Add((path, after));
    }

    static void Copy(string from, string to)
    {
        if (!Directory.Exists(from)) return;
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (var dir in Directory.GetDirectories(from)) Copy(dir, Path.Combine(to, Path.GetFileName(dir)));
    }
}
