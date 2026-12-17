using System.Reflection;
using Karu.Data.Dialect;
using Karu.Data.Migrations;
using Karu.Data.Providers;
using Karu.Metamodel;
using Karu.Model;
using Karu.Model.Diagnostics;
using Karu.Model.Extensions;
using Karu.Ui;
using Karu.Scenarios;

namespace Karu.Cli;

/// <summary>The <c>karu</c> console: validate, test, ui, migrations add, migrations check, migrate, fmt, --version. Arguments are parsed by hand (no packages).</summary>
public static class Program
{
    public const string Usage = """
        Usage: karu <command>

        Commands:
          validate <folder>                                           Check the model folder and print every problem
          test <folder> [feature]                                    Run scenarios in private SQLite databases
          ui <folder> [feature] [--user <name>]                       Print the effective UI (pages and navigation) as JSON
          migrations add <folder> [name]                              Write the next SQL migration script for every declared dialect
          migrations check <folder>                                   Exit 1 naming each difference between the model, its snapshot and every declared dialect's scripts; writes nothing
          migrate <folder> [--datasource <name>] [--database <file>]  Apply pending migration scripts to the data source
          db verify <folder> [--datasource <name>]                    Compare the mapped tables with the data source's schema; writes nothing
          db import <folder> --datasource <name> --feature <name> [--schema <s>] [--tables <glob>]... [--dry-run] [--force]  Write a feature's application and storage files from the data source's schema
          fmt [--check] <folder>                                      Rewrite the model files in the model style; --check writes nothing and exits 1 naming each file that would change
          --version                                                   Print the Karu version

        ui prints the UI as a user with every role sees it, or with --user as that dev user (infra/identity.yaml) sees it.
        migrate uses the data source named by --datasource, else KARU_DATASOURCE, else default;
        --database overrides the file of a sqlite data source.
        db verify prints one line per finding (error, warning, note) and exits 1 on any error; it uses the data source as migrate does.
        db import lists the feature in app.yaml, refuses existing feature files without --force and writes nothing with --dry-run.
        fmt keeps every comment and the order of keys, and writes nothing when the formatted model would load differently.
        """;

    /// <summary>The informational version (ADR-0029): the release tag's version, or 0.0.0-dev for local builds, with the
    /// commit the SDK appends after a plus sign.</summary>
    public static string Version =>
        typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0-dev";

    public static int Main(string[] args) => Run(args, Console.Out, Console.Error);

    /// <summary>Entry point for tests: results go to <paramref name="stdout"/>, problems and usage to <paramref name="stderr"/>.</summary>
    public static int Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        var io = new Io(stdout, stderr);
        if (args.Length == 0) return io.UsageError(null);
        switch (args[0])
        {
            case "--version" when args.Length == 1: stdout.WriteLine(Version); return 0;
            case "validate" when args.Length == 2: return Validate(args[1], io);
            case "test": return TestCommand(args, io);
            case "ui": return UiCommand(args, io);
            case "migrations" when args.Length is 3 or 4 && args[1] == "add": return MigrationsAdd(args[2], args.Length == 4 ? args[3] : null, io);
            case "migrations" when args.Length == 3 && args[1] == "check": return MigrationsCheck(args[2], io);
            case "migrate": return MigrateCommand(args, io);
            case "db": return DbCommand.Run(args[1..], stdout, stderr);
            case "fmt" when args.Length == 2 && !args[1].StartsWith("--"): return FormatCommand.Run(args[1], check: false, stdout, stderr);
            case "fmt" when args.Length == 3 && args[1] == "--check": return FormatCommand.Run(args[2], check: true, stdout, stderr);
            case "fmt" when args.Length == 3 && args[2] == "--check": return FormatCommand.Run(args[1], check: true, stdout, stderr);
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

    /// <summary>Design D11: model errors are printed alone (extensions are not loaded); otherwise the extensions are
    /// loaded and matched, and their diagnostics are printed with the model's, in file and line order.</summary>
    static int Validate(string folder, Io io)
    {
        var loaded = ModelLoader.Load(folder, DataSources.Known);
        IReadOnlyList<Diagnostic> diagnostics = loaded.Diagnostics;
        if (!loaded.HasErrors)
        {
            var built = MetamodelBuilder.Build(loaded);
            diagnostics = ExtensionLoader.Sort(loaded.Diagnostics.Concat(ExtensionLoader.Load(loaded, built.Model!, built.Notifications, built.Connectors, built.Jobs, built.Identity).Diagnostics));
        }
        var errors = PrintDiagnostics(diagnostics, io.Out, summary: diagnostics.Count > 0);
        if (errors > 0) return 1;
        io.Out.WriteLine("model is valid");
        return 0;
    }

    static int TestCommand(string[] args, Io io)
    {
        if (args.Length is not (2 or 3) || args.Skip(1).Any(a => string.IsNullOrWhiteSpace(a) || a.StartsWith('-')))
            return io.UsageError("test needs a model folder and optional manifest feature name; options are not supported");
        try
        {
            var loaded = ModelLoader.Load(args[1], DataSources.Known);
            var build = MetamodelBuilder.Build(loaded);
            if (build.HasErrors || build.Model == null)
            {
                PrintDiagnostics(build.Diagnostics, io.Err, summary: false);
                return 1;
            }
            var feature = args.Length == 3 ? args[2] : null;
            if (feature != null && loaded.Features.All(f => f.Folder != feature))
            {
                io.Err.WriteLine($"unknown feature '{feature}'; features: {string.Join(", ", loaded.Features.Select(f => f.Folder))}");
                return 2;
            }
            var cases = loaded.Features.Where(f => feature == null || f.Folder == feature).SelectMany(f => f.ScenarioSuite?.Cases ?? []).ToArray();
            if (cases.Length == 0)
            {
                PrintDiagnostics(build.Diagnostics, io.Err, summary: false);
                io.Out.WriteLine("0 scenario(s)");
                return 0;
            }
            var prepared = ScenarioPreparation.PrepareValidated(loaded, build);
            PrintDiagnostics(prepared.Diagnostics, io.Err, summary: false);
            foreach (var problem in prepared.Problems) PrintProblem(problem);
            if (!prepared.Succeeded)
            {
                if (prepared.Problems.Count == 0 && !prepared.Diagnostics.Any(d => d.Severity == Severity.Error)) io.Err.WriteLine("Scenario preparation failed.");
                return 1;
            }
            var suite = prepared.Suite!;
            var results = new List<ScenarioResult>();
            try { results.AddRange(ScenarioRunner.Run(suite, cases)); }
            finally
            {
                try { suite.Dispose(); }
                catch (Exception error)
                {
                    var problem = error is ScenarioFailure failure ? failure.Problem
                        : new ScenarioMismatch(new("app.yaml", 1, 1), "released suite resources", "Scenario suite cleanup failed.");
                    if (results.Count == 0) PrintProblem(problem);
                    else results[^1] = results[^1] with { Passed = false, Phase = ScenarioPhase.Cleanup,
                        Mismatches = Array.AsReadOnly(results[^1].Mismatches.Append(problem).ToArray()) };
                }
            }
            if (results.Count == 0) return 1;
            ScenarioReporter.Write(results, io.Out);
            return results.All(r => r.Passed) ? 0 : 1;
        }
        catch (ScenarioFailure error) { PrintProblem(error.Problem); return 1; }
        catch { io.Err.WriteLine("Scenario command failed; internal details are suppressed."); return 1; }

        void PrintProblem(ScenarioMismatch problem)
        {
            io.Err.WriteLine($"{problem.Location.File}:{problem.Location.Line}: expected: {problem.Expected}");
            io.Err.WriteLine("  actual: " + problem.Actual);
        }
    }

    /// <summary>Design D12: <c>ui &lt;folder&gt; [feature] [--user &lt;name&gt;]</c>; <c>--user</c> may stand anywhere after <c>ui</c>.</summary>
    static int UiCommand(string[] args, Io io)
    {
        string? folder = null, feature = null, user = null;
        var userSeen = false;
        for (var i = 1; i < args.Length; i++)
        {
            if (args[i] == "--user")
            {
                if (i + 1 >= args.Length || userSeen || args[i + 1].StartsWith("--")) return io.UsageError("--user needs a user name");
                user = args[++i];
                userSeen = true;
            }
            else if (args[i].StartsWith("--")) return io.UsageError($"unexpected argument: {args[i]}");
            else if (folder == null) folder = args[i];
            else if (feature == null) feature = args[i];
            else return io.UsageError($"unexpected argument: {args[i]}");
        }
        if (folder == null) return io.UsageError("ui needs a model folder");
        return Ui(folder, feature, user, io);
    }

    /// <summary>
    /// Design D9: builds the model as <c>validate</c> does and prints the effective UI as indented JSON on stdout
    /// (<c>modelCommit</c> empty). Diagnostics go to stderr so stdout stays JSON; errors add the summary and exit 1,
    /// a feature the model does not list exits 2. Design D12: with <paramref name="user"/> the UI is computed for that dev
    /// user of <c>infra/identity.yaml</c> (an unknown name, or a model without dev users, exits 2), without it for
    /// <see cref="Caller.Unrestricted"/>.
    /// </summary>
    static int Ui(string folder, string? feature, string? user, Io io)
    {
        var build = MetamodelBuilder.Build(Path.GetFullPath(folder), DataSources.Known);
        var errors = PrintDiagnostics(build.Diagnostics, io.Err, summary: build.HasErrors);
        if (errors > 0 || build.Model is null) return 1;
        if (feature != null && build.Model.Features.All(f => f.Name != feature))
        {
            io.Err.WriteLine($"unknown feature '{feature}'");
            return 2;
        }
        var caller = Caller.Unrestricted;
        if (user != null)
        {
            var devUsers = build.Identity?.DevUsers ?? [];
            if (devUsers.FirstOrDefault(u => u.Name == user) is not { } dev)
            {
                io.Err.WriteLine(devUsers.Count == 0
                    ? $"unknown user '{user}': the model has no dev users (declare them in infra/identity.yaml)"
                    : $"unknown user '{user}'; dev users: {string.Join(", ", devUsers.Select(u => u.Name))}");
                return 2;
            }
            caller = new Caller(dev.Name, new HashSet<string>(dev.Roles, StringComparer.Ordinal));
        }
        var ui = feature is null
            ? EffectiveUi.Compute(build.Model, build.Ui, caller)
            : EffectiveUi.ComputeFeature(build.Model, build.Ui, feature, caller);
        io.Out.WriteLine(System.Text.Json.JsonSerializer.Serialize(ui, IndentedJson));
        return 0;
    }

    static readonly System.Text.Json.JsonSerializerOptions IndentedJson = new(UiMetadata.JsonOptions) { WriteIndented = true };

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
            if (MappedEntities.Refusals(snapshotPath, model) is { Count: > 0 } refused)
            {
                foreach (var line in refused) io.Err.WriteLine(line);
                return 1;
            }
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
                io.Err.WriteLine("unsupported schema changes:");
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
            // add-alter-migrations D9: what the reviewer must supply, then dropped data and possible renames. Exit 0.
            if (plan.Review.Count > 0)
            {
                io.Out.WriteLine("review before `karu migrate` (replace each karu_review(...) call in every dialect's script):");
                foreach (var r in plan.Review) io.Out.WriteLine($"  {r}");
            }
            if (plan.Warnings.Count > 0)
            {
                io.Out.WriteLine("warnings:");
                foreach (var w in plan.Warnings) io.Out.WriteLine($"  {w}");
            }
            return 0;
        }
        catch (NotSupportedException e)
        {
            io.Err.WriteLine(e.Message); // add-sqlserver-provider D5: a dialect that cannot alter a table yet; nothing was written
            return 1;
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

    /// <summary>add-ci-and-governance D2/D3: compares the model, its snapshot and every declared dialect's scripts.
    /// Read-only: no database is opened and neither KARU_DATASOURCE nor KARU_DATABASE is read.</summary>
    static int MigrationsCheck(string folder, Io io)
    {
        var ctx = LoadModel(folder, io);
        if (ctx is null) return 1;
        var (model, root) = ctx.Value;
        IReadOnlyList<IDialectProvider> probes = [];
        try
        {
            if (MappedEntities.Refusals(Path.Combine(root, "migrations", ModelSnapshot.FileName), model) is { Count: > 0 } refused)
            {
                foreach (var line in refused) io.Err.WriteLine(line);
                return 1;
            }
            probes = DataSources.Probes(model);
            var result = MigrationCheck.Check(probes, Path.Combine(root, "migrations"), ModelSnapshot.From(model.Entities));
            if (result.Matches)
            {
                io.Out.WriteLine("migrations match the model");
                return 0;
            }
            io.Err.WriteLine("migrations differ from the model:");
            foreach (var line in result.Differences) io.Err.WriteLine($"  {line}");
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

        var result = new MigrationRunner(active.Provider).Migrate(active.DialectDir(root), active.DatabaseFile, active.Name, MappedEntities.OnlyMapped(model));
        foreach (var a in result.Applied) io.Out.WriteLine($"applied {a}");
        if (result.Failure is { Kind: MigrationFailureKind.UnknownScript or MigrationFailureKind.Unreachable
                or MigrationFailureKind.Unreviewed or MigrationFailureKind.PlatformSchema } refused)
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
