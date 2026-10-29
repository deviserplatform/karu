using Karu.Data.Migrations;
using Karu.Data.Sqlite;
using Karu.Metamodel;
using Karu.Model;
using Karu.Model.Diagnostics;
using ModelLimits = Karu.Model.DialectLimits;

namespace Karu.Cli;

/// <summary>The <c>karu</c> console: validate, migrations add, migrate. Arguments are parsed by hand (no packages).</summary>
public static class Program
{
    public const string Usage = """
        Usage: karu <command>

        Commands:
          validate <folder>                           Check the model folder and print every problem
          migrations add <folder> [name]              Write the next SQL migration script from the model diff
          migrate <folder> [--database <file>]        Apply pending migration scripts to the database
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

    static ModelLimits Limits(SqliteProvider p) => new(p.Name, p.Limits.MaxDecimalPrecision);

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
        var provider = new SqliteProvider(":memory:");
        var loaded = ModelLoader.Load(folder, Limits(provider));
        var errors = PrintDiagnostics(loaded.Diagnostics, io.Out, summary: loaded.Diagnostics.Count > 0);
        if (errors > 0) return 1;
        io.Out.WriteLine("model is valid");
        return 0;
    }

    /// <summary>Loads and validates the model; returns null (after printing diagnostics) when it has errors or is not SQLite.</summary>
    static (AppModel Model, SqliteProvider Provider, string Root, string DatabaseFile)? LoadModel(string folder, string? database, Io io)
    {
        var root = Path.GetFullPath(folder);
        var probe = new SqliteProvider(":memory:");
        var build = MetamodelBuilder.Build(root, Limits(probe));
        PrintDiagnostics(build.Diagnostics, io.Err, summary: false);
        if (build.HasErrors || build.Model is null)
        {
            io.Err.WriteLine("model has errors; fix them (see karu validate) first");
            return null;
        }
        var model = build.Model;
        if (model.DataSource.Dialect != SqliteProvider.DialectName)
        {
            io.Err.WriteLine($"dialect '{model.DataSource.Dialect}' is not supported; only sqlite is");
            return null;
        }
        var file = database ?? Path.Combine(root, model.DataSource.File ?? "data/app.db");
        var full = Path.GetFullPath(file);
        return (model, new SqliteProvider(full), root, full);
    }

    static int MigrationsAdd(string folder, string? name, Io io)
    {
        var ctx = LoadModel(folder, null, io);
        if (ctx is null) return 1;
        var (model, provider, root, _) = ctx.Value;
        var snapshotPath = Path.Combine(root, "migrations", ModelSnapshot.FileName);
        var dialectDir = Path.Combine(root, "migrations", provider.Name);
        try
        {
            var plan = ScriptWriter.Plan(provider, dialectDir, ModelSnapshot.Load(snapshotPath), ModelSnapshot.From(model.Entities), name);
            if (plan.Unsupported.Count > 0)
            {
                io.Err.WriteLine("unsupported schema changes (only adding new entities is supported):");
                foreach (var u in plan.Unsupported) io.Err.WriteLine($"  {u}");
                return 1;
            }
            if (plan.NoChanges || plan.Script is null)
            {
                io.Out.WriteLine("no schema changes");
                return 0;
            }
            var scriptPath = ScriptWriter.Write(dialectDir, plan.Script);
            var written = ScriptWriter.WriteSnapshot(snapshotPath, ModelSnapshot.From(model.Entities));
            io.Out.WriteLine(Path.GetRelativePath(Directory.GetCurrentDirectory(), scriptPath));
            io.Out.WriteLine(Path.GetRelativePath(Directory.GetCurrentDirectory(), written));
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
    }

    static int MigrateCommand(string[] args, Io io)
    {
        string? folder = null, database = null;
        for (var i = 1; i < args.Length; i++)
        {
            if (args[i] == "--database")
            {
                if (i + 1 >= args.Length || database != null) return io.UsageError("--database needs a file");
                database = args[++i];
            }
            else if (folder == null && !args[i].StartsWith("--")) folder = args[i];
            else return io.UsageError($"unexpected argument: {args[i]}");
        }
        if (folder == null) return io.UsageError("migrate needs a model folder");

        var ctx = LoadModel(folder, database, io);
        if (ctx is null) return 1;
        var (_, provider, root, dbFile) = ctx.Value;
        Directory.CreateDirectory(Path.GetDirectoryName(dbFile)!);

        var result = new MigrationRunner(provider).Migrate(Path.Combine(root, "migrations", provider.Name), dbFile);
        foreach (var a in result.Applied) io.Out.WriteLine($"applied {a}");
        if (result.Failure is { Kind: MigrationFailureKind.UnknownScript } unknown)
        {
            io.Err.WriteLine(unknown.Message);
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
