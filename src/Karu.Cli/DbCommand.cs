using Karu.Data.Migrations;
using Karu.Data.Providers;
using Karu.Metamodel;
using Karu.Model;
using Karu.Model.Diagnostics;

namespace Karu.Cli;

/// <summary>
/// <c>karu db verify &lt;folder&gt; [--datasource &lt;name&gt;]</c> (add-storage-mapping design D14): compares the mapped
/// entities with the data source's schema and writes nothing. Never prints a connection string or any part of it.
/// </summary>
public static class DbCommand
{
    /// <summary>Printed when every mapped table matches.</summary>
    public const string Matches = "mapped tables match the model";

    /// <param name="args">Everything after <c>db</c>.</param>
    /// <param name="env">Environment lookup for the data source; null reads the process environment.</param>
    public static int Run(string[] args, TextWriter stdout, TextWriter stderr, Func<string, string?>? env = null)
    {
        if (args.Length > 0 && args[0] == "import") return DbImportCommand.Run(args[1..], stdout, stderr, env);
        if (args.Length == 0 || args[0] != "verify") return UsageError(stderr, "db needs a subcommand: verify or import");
        string? folder = null, datasource = null;
        for (var i = 1; i < args.Length; i++)
        {
            if (args[i] == "--datasource")
            {
                if (i + 1 >= args.Length || datasource is not null) return UsageError(stderr, "--datasource needs a data source name");
                datasource = args[++i];
            }
            else if (folder is null && !args[i].StartsWith("--")) folder = args[i];
            else return UsageError(stderr, $"unexpected argument: {args[i]}");
        }
        if (folder is null) return UsageError(stderr, "db verify needs a model folder");

        var root = Path.GetFullPath(folder);
        var build = MetamodelBuilder.Build(root, DataSources.Known);
        foreach (var d in build.Diagnostics) stderr.WriteLine(d);
        if (build.HasErrors || build.Model is null)
        {
            stderr.WriteLine("model has errors; fix them (see karu validate) first");
            return 1;
        }
        var model = build.Model;

        var selection = DataSources.Select(model, root, datasource, null, env);
        if (selection.Error is { } error)
        {
            if (error.IsUsageError) return UsageError(stderr, error.Message);
            stderr.WriteLine(error.Message);
            return 1;
        }
        using var active = selection.Active!;
        if (!model.Entities.Any(e => e.IsMapped))
        {
            stdout.WriteLine("the model has no mapped entities; nothing to verify");
            return 0;
        }
        // Opening a SQLite connection creates a missing file: verify must not write.
        if (active.DatabaseFile is { } file && !File.Exists(file))
        {
            stderr.WriteLine($"Database file '{file}' does not exist; build it first.");
            return 1;
        }
        if (!MigrationStatus.TryOpen(active.Provider, active.Name, out var connection, out _))
        {
            // The driver's message can hold the host, port or user: name only the data source.
            stderr.WriteLine($"Data source '{active.Name}' cannot be reached.");
            return 1;
        }
        using (connection)
        {
            IReadOnlyList<MappedSchemaFinding> findings;
            try { findings = MappedSchemaCheck.Check(model, active.Provider, connection!, active.Dialect); }
            catch (System.Data.Common.DbException)
            {
                stderr.WriteLine($"The mapped tables could not be read from data source '{active.Name}'.");
                return 1;
            }
            foreach (var f in findings) stdout.WriteLine(f);
            var errors = findings.Count(f => f.Severity == MappedSchemaSeverity.Error);
            if (errors > 0)
            {
                stderr.WriteLine($"{errors} error(s) in the mapped tables of data source '{active.Name}'");
                return 1;
            }
            stdout.WriteLine(Matches);
            return 0;
        }
    }

    internal static int UsageError(TextWriter stderr, string message)
    {
        stderr.WriteLine(message);
        stderr.WriteLine(Program.Usage);
        return 2;
    }
}
