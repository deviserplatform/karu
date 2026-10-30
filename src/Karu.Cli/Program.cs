using Karu.Data.Dialect;
using Karu.Data.Migrations;
using Karu.Data.Providers;
using Karu.Metamodel;
using Karu.Model;
using Karu.Model.Diagnostics;

namespace Karu.Cli;

/// <summary>The <c>karu</c> console: validate, migrations add, migrate. Arguments are parsed by hand (no packages).</summary>
public static class Program
{
    public const string Usage = """
        Usage: karu <command>

        Commands:
          validate <folder>                                           Check the model folder and print every problem
          migrations add <folder> [name]                              Write the next SQL migration script for every declared dialect
          migrate <folder> [--datasource <name>] [--database <file>]  Apply pending migration scripts to the data source

        migrate uses the data source named by --datasource, else KARU_DATASOURCE, else default;
        --database overrides the file of a sqlite data source.
        """;

    public static int Main(string[] args) => Run(args, Console.Out, Console.Error);

    /// <summary>Entry point for tests: results go to <paramref name="stdout"/>, problems and usage to <paramref name="stderr"/>.</summary>
    public static int Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        var io = new Io(stdout, stderr);
        if (args.Length == 0) return io.UsageError(null);
        switch (args[0])
        {
            case "validate" when args.Length == 2: return Validate(args[1], io);
            case "migrations" when args.Length is 3 or 4 && args[1] == "add": return MigrationsAdd(args[2], args.Length == 4 ? args[3] : null, io);
            case "migrate": return MigrateCommand(args, io);
            default: return io.UsageError($"unknown or incomplete command: {string.Join(' ', args)}");
        }
    }

    sealed record Io(TextWriter Out, TextWriter Err)
    {
        public int UsageError(string? message)
        {
            if (message != null) Err.WriteLine(message);
            Err.WriteLine(Usage);
            return 2;
        }
    }

    static int PrintDiagnostics(IEnumerable<Diagnostic> diagnostics, TextWriter w, bool summary)
    {
        var list = diagnostics.ToList();
        foreach (var d in list) w.WriteLine(d);
        var errors = list.Count(d => d.Severity == Severity.Error);
        if (summary) w.WriteLine($"{errors} error(s), {list.Count - errors} warning(s)");
        return errors;
    }

    static int Validate(string folder, Io io)
    {
        var loaded = ModelLoader.Load(folder, DataSources.Known);
        var errors = PrintDiagnostics(loaded.Diagnostics, io.Out, summary: loaded.Diagnostics.Count > 0);
        if (errors > 0) return 1;
        io.Out.WriteLine("model is valid");
        return 0;
    }

    /// <summary>Loads and validates the model against every known dialect; returns null (after printing diagnostics) on errors.</summary>
    static (AppModel Model, string Root)? LoadModel(string folder, Io io)
    {
        var root = Path.GetFullPath(folder);
        var build = MetamodelBuilder.Build(root, DataSources.Known);
        PrintDiagnostics(build.Diagnostics, io.Err, summary: false);
        if (build.HasErrors || build.Model is null)
        {
            io.Err.WriteLine("model has errors; fix them (see karu validate) first");
            return null;
        }
        return (build.Model, root);
    }

    static string Relative(string path) => Path.GetRelativePath(Directory.GetCurrentDirectory(), path);

    static int MigrationsAdd(string folder, string? name, Io io)
    {
        var ctx = LoadModel(folder, io);
        if (ctx is null) return 1;
        var (model, root) = ctx.Value;
        var migrationsDir = Path.Combine(root, "migrations");
        var snapshotPath = Path.Combine(migrationsDir, ModelSnapshot.FileName);
        IReadOnlyList<IDialectProvider> probes = [];
        try
        {
            // Design D7: one script per declared dialect, same number and name; the snapshot is shared.
            probes = DataSources.Probes(model);
            var snapshot = ModelSnapshot.From(model.Entities);
            var plan = ScriptWriter.PlanAll(probes, migrationsDir, ModelSnapshot.Load(snapshotPath), snapshot, name);
            if (plan.AlignmentMessage is { } misaligned)
            {
                io.Err.WriteLine(misaligned);
                return 1;
            }
            if (plan.Unsupported.Count > 0)
            {
                io.Err.WriteLine("unsupported schema changes (only adding new entities is supported):");
                foreach (var u in plan.Unsupported) io.Err.WriteLine($"  {u}");
                return 1;
            }
            if (plan.NoChanges || plan.Scripts.Count == 0)
            {
                io.Out.WriteLine("no schema changes");
                return 0;
            }
            var written = plan.Scripts.Select(s => ScriptWriter.Write(s.DialectDir, s.Script)).ToList();
            written.Add(ScriptWriter.WriteSnapshot(snapshotPath, snapshot));
            foreach (var path in written) io.Out.WriteLine(Relative(path));
            return 0;
        }
        catch (SnapshotFormatException e)
        {
            io.Err.WriteLine(e.Message); // design D6: regenerate the migrations and recreate the database
            return 1;
        }
        catch (Exception e) when (e is ArgumentException or FormatException or System.Text.Json.JsonException or IOException)
        {
            io.Err.WriteLine(e.Message);
            return 1;
        }
        finally
        {
            foreach (var p in probes) (p as IDisposable)?.Dispose();
        }
    }

    static int MigrateCommand(string[] args, Io io)
    {
        string? folder = null, database = null, datasource = null;
        bool databaseSeen = false, datasourceSeen = false;
        for (var i = 1; i < args.Length; i++)
        {
            if (args[i] == "--database")
            {
                if (i + 1 >= args.Length || databaseSeen) return io.UsageError("--database needs a file");
                database = args[++i];
                databaseSeen = true;
            }
            else if (args[i] == "--datasource")
            {
                if (i + 1 >= args.Length || datasourceSeen) return io.UsageError("--datasource needs a data source name");
                datasource = args[++i];
                datasourceSeen = true;
            }
            else if (folder == null && !args[i].StartsWith("--")) folder = args[i];
            else return io.UsageError($"unexpected argument: {args[i]}");
        }
        if (folder == null) return io.UsageError("migrate needs a model folder");

        var ctx = LoadModel(folder, io);
        if (ctx is null) return 1;
        var (model, root) = ctx.Value;

        // Design D6: --datasource, else KARU_DATASOURCE (read by Select), else default.
        var selection = DataSources.Select(model, root, datasource, database);
        if (selection.Error is { } error)
        {
            if (error.IsUsageError) return io.UsageError(error.Message);
            io.Err.WriteLine(error.Message);
            return 1;
        }
        using var active = selection.Active!;
        if (active.DatabaseFile is { } file) Directory.CreateDirectory(Path.GetDirectoryName(file)!); // sqlite only (D7)

        var result = new MigrationRunner(active.Provider).Migrate(active.DialectDir(root), active.DatabaseFile, active.Name);
        foreach (var a in result.Applied) io.Out.WriteLine($"applied {a}");
        if (result.Failure is { Kind: MigrationFailureKind.UnknownScript or MigrationFailureKind.Unreachable } refused)
        {
            io.Err.WriteLine(refused.Message);
            return 1;
        }
        if (result.Failure is { } f)
        {
            io.Err.WriteLine($"migration {f.Script} failed and was rolled back: {f.Message}");
            return 1;
        }
        if (result.Applied.Count == 0) io.Out.WriteLine("database is up to date");
        return 0;
    }
}
