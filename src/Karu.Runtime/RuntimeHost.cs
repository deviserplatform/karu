using Karu.Data.Migrations;
using Karu.Data.Providers;
using Karu.Data.Records;
using Karu.Metamodel;
using Karu.Model;
using Karu.Ui;
using Microsoft.Extensions.FileProviders;

namespace Karu.Runtime;

/// <summary>Builds the web application in the order of design §9.</summary>
public static class RuntimeHost
{
    /// <param name="env">Environment lookup (model commit, the KARU_DATASOURCE fallback, the data source's connection
    /// variable); null reads the process environment.</param>
    /// <exception cref="RuntimeStartupException">Exit 2 for option, model and data source selection errors; exit 3 for
    /// migration status problems, including a data source that cannot be reached.</exception>
    public static WebApplication Build(RuntimeOptions options, string[]? args = null, Action<ILoggingBuilder>? configureLogging = null,
        Func<string, string?>? env = null)
    {
        env ??= Environment.GetEnvironmentVariable;
        var root = Path.GetFullPath(options.ModelFolder);
        if (!Directory.Exists(root))
            throw new RuntimeStartupException(2, [$"Model folder '{root}' does not exist."]);

        var commit = ModelCommitResolver.Resolve(root, env);

        var build = MetamodelBuilder.Build(root, DataSources.Known);
        if (build.HasErrors || build.Model is null)
        {
            var lines = build.Diagnostics.Select(d => d.ToString()).ToList();
            lines.Add("model has errors; fix them (see `karu validate`) before starting the runtime");
            throw new RuntimeStartupException(2, lines);
        }
        var model = build.Model;

        var webRoot = options.WebRoot is null ? null : Path.GetFullPath(options.WebRoot);
        if (webRoot is not null && !Directory.Exists(webRoot))
            throw new RuntimeStartupException(2, [$"Web root '{webRoot}' does not exist."]);

        var selection = DataSources.Select(model, root, options.DataSource, options.Database, env);
        if (selection.Active is not { } active)
            throw new RuntimeStartupException(2, [selection.Error!.Message]);

        // The active data source (a PostgreSQL provider owns a connection pool) belongs to the app's service provider
        // once the app is built (disposed with the app); until then a failure disposes it here.
        WebApplication? app = null;
        try
        {
            var provider = active.Provider;
            provider.RegisterTypeHandlers();

            var problems = MigrationStatus.Check(
                provider, active.DatabaseFile,
                active.DialectDir(root),
                Path.Combine(root, "migrations", ModelSnapshot.FileName),
                ModelSnapshot.From(model.Entities),
                active.Name);
            if (problems.Count > 0)
                throw new RuntimeStartupException(3, problems.Select(p => p.Message).ToList());

            var ui = EffectiveUi.Compute(model, build.Ui) with { ModelCommit = commit.Commit };
            var metadataJson = System.Text.Json.JsonSerializer.Serialize(ui, UiMetadata.JsonOptions);

            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args });
            configureLogging?.Invoke(builder.Logging);
            // A factory registration: the container disposes what its factories return (not instances given to AddSingleton).
            builder.Services.AddSingleton(_ => active);
            builder.Services.AddSingleton(sp => new RecordService(sp.GetRequiredService<ActiveDataSource>().Provider, model));
            var built = builder.Build();
            _ = built.Services.GetRequiredService<ActiveDataSource>(); // resolved now, so the container owns it from here
            app = built;

            var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Karu.Runtime");
            if (commit.Warning is not null) logger.LogWarning("{Warning}", commit.Warning);
            foreach (var w in build.Diagnostics) logger.LogWarning("{Diagnostic}", w.ToString());
            logger.LogInformation(
                "Karu runtime starting: model {Model} at {ModelFolder}, commit {ModelCommit}, data source {DataSource}, dialect {Dialect}",
                model.Name, root, commit.Commit, active.Name, active.Dialect);

            app.UseMiddleware<ModelCommitMiddleware>(commit.Commit);
            ApiEndpoints.Map(app, model, build.Ui, metadataJson);

            if (webRoot is not null)
            {
                var files = new PhysicalFileProvider(webRoot);
                app.UseStaticFiles(new StaticFileOptions { FileProvider = files });
                app.MapFallbackToFile("index.html", new StaticFileOptions { FileProvider = files });
            }
            return app;
        }
        catch
        {
            if (app is null) active.Dispose();
            else ((IDisposable)app).Dispose();
            throw;
        }
    }
}
