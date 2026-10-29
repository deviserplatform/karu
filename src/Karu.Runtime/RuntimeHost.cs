using Karu.Data.Migrations;
using Karu.Data.Query;
using Karu.Data.Records;
using Karu.Metamodel;
using Karu.Model;
using Karu.Data.Sqlite;
using Karu.Ui;
using Microsoft.Extensions.FileProviders;
using ModelLimits = Karu.Model.DialectLimits;

namespace Karu.Runtime;

/// <summary>Builds the web application in the order of design §9.</summary>
public static class RuntimeHost
{
    public static WebApplication Build(RuntimeOptions options, string[]? args = null, Action<ILoggingBuilder>? configureLogging = null)
    {
        Func<string, string?> env = Environment.GetEnvironmentVariable;
        var root = Path.GetFullPath(options.ModelFolder);
        if (!Directory.Exists(root))
            throw new RuntimeStartupException(2, [$"Model folder '{root}' does not exist."]);

        var commit = ModelCommitResolver.Resolve(root, env);

        var probe = new SqliteProvider(":memory:");
        var limits = new ModelLimits(probe.Name, probe.Limits.MaxDecimalPrecision);
        var build = MetamodelBuilder.Build(root, limits);
        if (build.HasErrors || build.Model is null)
        {
            var lines = build.Diagnostics.Select(d => d.ToString()).ToList();
            lines.Add("model has errors; fix them (see `karu validate`) before starting the runtime");
            throw new RuntimeStartupException(2, lines);
        }
        var model = build.Model;
        if (model.DataSource.Dialect != SqliteProvider.DialectName)
            throw new RuntimeStartupException(2, [$"dialect '{model.DataSource.Dialect}' is not supported; only sqlite is"]);

        var databaseFile = Path.GetFullPath(options.Database ?? Path.Combine(root, model.DataSource.File ?? "data/app.db"));
        var provider = new SqliteProvider(databaseFile);
        provider.RegisterTypeHandlers();

        var problems = MigrationStatus.Check(
            provider, databaseFile,
            Path.Combine(root, "migrations", provider.Name),
            Path.Combine(root, "migrations", ModelSnapshot.FileName),
            ModelSnapshot.From(model.Entities));
        if (problems.Count > 0)
            throw new RuntimeStartupException(3, problems.Select(p => p.Message).ToList());

        var ui = DefaultUi.Compute(model) with { ModelCommit = commit.Commit };
        var metadataJson = System.Text.Json.JsonSerializer.Serialize(ui, UiMetadata.JsonOptions);

        var webRoot = options.WebRoot is null ? null : Path.GetFullPath(options.WebRoot);
        if (webRoot is not null && !Directory.Exists(webRoot))
            throw new RuntimeStartupException(2, [$"Web root '{webRoot}' does not exist."]);

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args });
        configureLogging?.Invoke(builder.Logging);
        builder.Services.AddSingleton(new RecordService(provider, model));
        var app = builder.Build();

        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Karu.Runtime");
        if (commit.Warning is not null) logger.LogWarning("{Warning}", commit.Warning);
        foreach (var w in build.Diagnostics) logger.LogWarning("{Diagnostic}", w.ToString());
        logger.LogInformation("Karu runtime starting: model {Model} at {ModelFolder}, commit {ModelCommit}, dialect {Dialect}",
            model.Name, root, commit.Commit, provider.Name);

        app.UseMiddleware<ModelCommitMiddleware>(commit.Commit);
        ApiEndpoints.Map(app, model, metadataJson);

        if (webRoot is not null)
        {
            var files = new PhysicalFileProvider(webRoot);
            app.UseStaticFiles(new StaticFileOptions { FileProvider = files });
            app.MapFallbackToFile("index.html", new StaticFileOptions { FileProvider = files });
        }
        return app;
    }
}
