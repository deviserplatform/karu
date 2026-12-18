using Karu.Data.Commands;
using Karu.Data.Notifications;
using Karu.Data.Migrations;
using Karu.Data.Platform;
using Karu.Data.Query.SqlQueries;
using Karu.Data.Providers;
using Karu.Data.Records;
using Karu.Extensions;
using Karu.Metamodel;
using Karu.Metamodel.Infra;
using Karu.Model;
using Karu.Model.Extensions;
using Karu.Runtime.Identity;
using Microsoft.Extensions.FileProviders;

namespace Karu.Runtime;

/// <summary>Builds the web application in the order of design §9.</summary>
public static class RuntimeHost
{
    /// <summary>Logged as a warning at startup when the model declares no roles (design D4).</summary>
    public const string NoRolesWarning = "the model declares no roles: access checks are off";

    /// <param name="time">The platform clock (add-jobs-and-escalation D12): registered as a singleton and given to every service that
    /// takes one, to Quartz and to the delivery worker; <see cref="TimeProvider.System"/> when null. Tests pass a fake.</param>
    /// <param name="env">Environment lookup (model commit, the KARU_DATASOURCE fallback, the data source's connection
    /// variable); null reads the process environment.</param>
    /// <exception cref="RuntimeStartupException">Exit 2 for option, model and data source selection errors; exit 3 for
    /// migration status problems, including a data source that cannot be reached. Exit 2 also when infra/identity.yaml
    /// declares devIdentity and the environment (args <c>--environment</c>, ASPNETCORE_ENVIRONMENT) is not Development.</exception>
    public static WebApplication Build(RuntimeOptions options, string[]? args = null, Action<ILoggingBuilder>? configureLogging = null,
        Func<string, string?>? env = null, TimeProvider? time = null)
    {
        env ??= Environment.GetEnvironmentVariable;
        time ??= TimeProvider.System;
        var root = Path.GetFullPath(options.ModelFolder);
        if (!Directory.Exists(root))
            throw new RuntimeStartupException(2, [$"Model folder '{root}' does not exist."]);

        var commit = ModelCommitResolver.Resolve(root, env);

        // Design D11: the loaded model and the metamodel, then the extensions (only for a model without errors).
        var loaded = ModelLoader.Load(root, DataSources.Known);
        var build = MetamodelBuilder.Build(loaded);
        if (build.HasErrors || build.Model is null) throw ModelErrors(build.Diagnostics);
        var model = build.Model;

        var extensions = ExtensionLoader.Load(loaded, model, build.Notifications, build.Connectors, build.Jobs, build.Identity);
        var diagnostics = ExtensionLoader.Sort(build.Diagnostics.Concat(extensions.Diagnostics));
        if (extensions.HasErrors || extensions.Invoker is null) throw ModelErrors(diagnostics);

        var webRoot = options.WebRoot is null ? null : Path.GetFullPath(options.WebRoot);
        if (webRoot is not null && !Directory.Exists(webRoot))
            throw new RuntimeStartupException(2, [$"Web root '{webRoot}' does not exist."]);

        var selection = DataSources.Select(model, root, options.DataSource, options.Database, env,
            readOnlySession: model.SqlQueries.Any());
        if (selection.Active is not { } active)
            throw new RuntimeStartupException(2, [selection.Error!.Message]);

        // The active data source (a PostgreSQL provider owns a connection pool) belongs to the app's service provider
        // once the app is built (disposed with the app); until then a failure disposes it here.
        WebApplication? app = null;
        try
        {
            var provider = active.Provider;
            provider.RegisterTypeHandlers();

            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args });
            // Design D5: the development identity never runs outside Development (checked before migrations, so a
            // production start is refused for what it is).
            if (build.Identity is { DevUsers.Count: > 0 } && !builder.Environment.IsDevelopment())
                throw new RuntimeStartupException(2, [DevIdentity.RefusedMessage]);
            // Design D10: LogChannel writes message texts to the log; it runs in Development only.
            if (build.Notifications.Channels.Any(c => c.Adapter == NotificationBindingDef.LogAdapter) && !builder.Environment.IsDevelopment())
                throw new RuntimeStartupException(2, [LogChannel.RefusedMessage]);
            // Design D11 (add-connector-ports): the settings the bound adapters need are resolved here, so a missing value
            // stops the start (exit 2) before any migration check; the gateway and the invoker are registered.
            ConnectorStartup.Configure(builder, loaded, model, build.Connectors, extensions, env);
            builder.Services.AddSingleton(time);
            // Design D8 (add-oidc-sign-in): one identity runs; the provider's settings are resolved here (exit 2 before
            // any migration check) and only when the provider runs.
            var identityMode = IdentityStartup.Select(build.Identity, options.Identity, builder.Environment.IsDevelopment(), model.AccessChecks);
            var identityValues = identityMode == IdentityMode.Oidc
                ? IdentityStartup.ResolveProvider(builder, loaded, model.Name, build.Identity!.Provider!, env)
                : null;

            var mappedFindings = new List<MappedSchemaFinding>();
            var problems = MigrationStatus.Check(
                provider, active.DatabaseFile,
                active.DialectDir(root),
                Path.Combine(root, "migrations", ModelSnapshot.FileName),
                ModelSnapshot.From(model.Entities),
                active.Name, model, mappedFindings);
            if (problems.Count > 0)
                throw new RuntimeStartupException(3, problems.Select(p => p.Message).ToList());

            // Design D11 (add-sql-queries): the active dialect's file of every sql query is prepared (never run) and its
            // columns compared with the declared ones; a difference is a model error found against the database (exit 2).
            if (model.SqlQueries.Any())
            {
                // Design D10 (add-sqlserver-migrations): the login that runs sql queries must be one that can only read (exit 3).
                var loginProblems = provider.CheckReadOnlySession(active.Name);
                if (loginProblems.Count > 0) throw new RuntimeStartupException(3, [.. loginProblems]);
                var columnProblems = SqlColumnCheck.Check(provider, model);
                if (columnProblems.Count > 0) throw SqlColumnErrors(loaded, columnProblems);
            }

            // Platform DDL and registries share the runner's single locked initialization transaction.
            // Application migrations remain operator-applied and must pass their gate first.
            try
            {
                new PlatformMigrationRunner(provider.PlatformMigrations).Initialize((connection, transaction) =>
                    new PlatformRegistrySynchronizer(provider).Synchronize(model, connection, transaction, build.Notifications.Channels.Select(c => c.Name).ToArray()));
            }
            catch (RegistryConflictException error)
            {
                throw new RuntimeStartupException(3, [$"{error.Code}: {error.Message}"]);
            }
            catch (PlatformMigrationException error)
            {
                throw new RuntimeStartupException(3, [error.Message]);
            }
            catch (Exception)
            {
                // Provider failures may contain SQL, credentials or connection strings. Never print those at startup.
                throw new RuntimeStartupException(3, ["Platform initialization failed; no platform changes were committed."]);
            }

            // Design D10: the metadata body per role set, computed on first use. Without roles there is one body, the
            // unrestricted one, computed now as before.
            var metadata = new MetadataCache(model, build.Ui, commit.Commit);
            if (!model.AccessChecks) _ = metadata.For(Caller.Unrestricted);

            configureLogging?.Invoke(builder.Logging);
            // A factory registration: the container disposes what its factories return (not instances given to AddSingleton).
            builder.Services.AddSingleton(_ => active);
            builder.Services.AddSingleton(sp => new PlatformUserStore(sp.GetRequiredService<ActiveDataSource>().Provider, time));
            builder.Services.AddSingleton<IApproverDirectory>(sp => new PlatformUserDirectory(sp.GetRequiredService<ActiveDataSource>().Provider, sp.GetRequiredService<PlatformUserStore>()));
            // Design D10: the delivery worker exists when the model declares a rule or the binding has a channel beyond in-app (Pending
            // rows of an earlier model may wait for it). It is also the context's wake signal, so a committed write wakes it.
            if (model.Notifications.Any() || build.Notifications.Channels.Any(c => c.Adapter != NotificationBindingDef.InAppAdapter))
            {
                builder.Services.AddSingleton(sp =>
                {
                    var loggers = sp.GetRequiredService<ILoggerFactory>();
                    var channels = new Dictionary<string, Karu.Extensions.Sdk.INotificationChannel>(extensions.Channels, StringComparer.Ordinal);
                    foreach (var channel in build.Notifications.Channels.Where(c => c.Adapter == NotificationBindingDef.LogAdapter))
                        channels[channel.Name] = new LogChannel(loggers.CreateLogger(LogChannel.Category));
                    var runner = new DeliveryRunner(sp.GetRequiredService<ActiveDataSource>().Provider, build.Notifications, channels,
                        NotificationDeliveryWorker.LinkBuilder(model, build.Ui), onError: (id, error) => loggers.CreateLogger("Karu.Runtime").LogError(error, "Delivery {Delivery} failed unexpectedly; it is tried again later.", id));
                    return new NotificationDeliveryWorker(runner, loggers.CreateLogger("Karu.Runtime"), time: time);
                });
                builder.Services.AddHostedService(sp => sp.GetRequiredService<NotificationDeliveryWorker>());
            }
            // Enable the gate for every runtime write, not just models with current definitions (history survives removal).
            builder.Services.AddSingleton(sp => new Karu.Data.Approvals.ApprovalRuntimeContext(
                sp.GetRequiredService<PlatformUserStore>(), sp.GetRequiredService<IApproverDirectory>(), commit.Commit,
                DevIdentity.SubjectFor, build.Notifications, sp.GetService<NotificationDeliveryWorker>()));
            // Design D11: the extension invoker (with no contracts for a model without extensions) computes fields and
            // runs rules; RecordActions evaluates conditions only.
            builder.Services.AddSingleton(sp => new RecordService(sp.GetRequiredService<ActiveDataSource>().Provider, model, sp.GetRequiredService<InProcessInvoker>(),
                sp.GetRequiredService<Karu.Data.Approvals.ApprovalRuntimeContext>(), time));
            builder.Services.AddSingleton(sp => new CommandService(sp.GetRequiredService<ActiveDataSource>().Provider, model, time, sp.GetRequiredService<InProcessInvoker>(),
                sp.GetRequiredService<Karu.Data.Approvals.ApprovalRuntimeContext>()));
            builder.Services.AddSingleton(sp => new Karu.Data.Approvals.ApprovalDecisionService(
                sp.GetRequiredService<ActiveDataSource>().Provider, model, sp.GetRequiredService<Karu.Data.Approvals.ApprovalRuntimeContext>(), sp.GetRequiredService<InProcessInvoker>(), time));
            builder.Services.AddSingleton(sp => new Karu.Data.Approvals.ApprovalPendingService(
                sp.GetRequiredService<ActiveDataSource>().Provider, model, sp.GetRequiredService<Karu.Data.Approvals.ApprovalRuntimeContext>(), time));
            builder.Services.AddSingleton(sp => new Karu.Data.Approvals.ApprovalRecordService(
                sp.GetRequiredService<ActiveDataSource>().Provider, model, sp.GetRequiredService<Karu.Data.Approvals.ApprovalRuntimeContext>(), time));
            builder.Services.AddSingleton(sp => new Karu.Data.Notifications.NotificationInboxService(
                sp.GetRequiredService<ActiveDataSource>().Provider, model, sp.GetRequiredService<Karu.Data.Approvals.ApprovalRuntimeContext>(), time));
            builder.Services.AddSingleton(sp => new RecordActions(sp.GetRequiredService<ActiveDataSource>().Provider, model));
            builder.Services.AddSingleton(metadata);
            builder.Services.AddSingleton(sp => new SqlQueryService(sp.GetRequiredService<ActiveDataSource>().Provider));
            // add-jobs-and-escalation D12: the scheduler, job runner and escalation exist only for a model with a job or an escalating step.
            JobStartup.Configure(builder, model, build.Jobs, extensions, commit.Commit, time);
            IdentityStartup.Configure(builder, identityMode, model, build.Identity, identityValues, extensions.IdentityAdapter, time);
            var built = builder.Build();
            _ = built.Services.GetRequiredService<ActiveDataSource>(); // resolved now, so the container owns it from here
            app = built;

            var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Karu.Runtime");
            if (commit.Warning is not null) logger.LogWarning("{Warning}", commit.Warning);
            foreach (var w in diagnostics) logger.LogWarning("{Diagnostic}", w.ToString());
            if (!model.AccessChecks) logger.LogWarning("{Warning}", NoRolesWarning);
            // Design D14: warnings and notes of the mapped schema check; its errors stopped the start above.
            foreach (var finding in mappedFindings)
                logger.Log(finding.Severity == MappedSchemaSeverity.Warning ? LogLevel.Warning : LogLevel.Information, "{Finding}", finding.ToString());
            logger.LogInformation(
                "Karu runtime starting: model {Model} at {ModelFolder}, commit {ModelCommit}, data source {DataSource}, dialect {Dialect}",
                model.Name, root, commit.Commit, active.Name, active.Dialect);
            foreach (var project in extensions.Projects)
                logger.LogInformation("Extension project {Project} loaded from {Dll}", project.Name, project.Dll);

            app.UseMiddleware<ModelCommitMiddleware>(commit.Commit);
            // Design D9 (add-backoffice-shell): GET /theme.css answers before authentication, the gate, static files and the
            // SPA fallback; the file is read and validated again on every request.
            ThemeEndpoints.Use(app, loaded.Root, loaded.Theme?.Selection, logger);
            app.Use(async (context, next) =>
            {
                try { await next(context); }
                catch (Exception error) when (!context.Response.HasStarted && ApprovalErrors.Map(error) is { } result)
                {
                    // Root services have rolled back/unwound first. Full cause is internal; the mapper exposes only
                    // pinned safe messages or the normal command validation/refusal envelope on every write route.
                    if (error is Karu.Data.Approvals.ApprovalFailedException)
                        logger.LogError(error, "Approval work failed on {Method} {Path}; trace {Trace}", context.Request.Method, context.Request.Path.Value, context.TraceIdentifier);
                    else logger.LogWarning("Approval work refused on {Method} {Path}; trace {Trace}", context.Request.Method, context.Request.Path.Value, context.TraceIdentifier);
                    await result.ExecuteAsync(context);
                }
            });
            IdentityStartup.UseBeforeGate(app, identityMode);
            app.UseAccessGate(model);
            IdentityStartup.UseAfterGate(app, identityMode);
            IdentityStartup.MapEndpoints(app, identityMode);
            SessionEndpoints.Map(app, model, build.Identity, identityMode);
            ApiEndpoints.Map(app, model, build.Ui, metadata);
            ApprovalEndpoints.Map(app, model);
            NotificationEndpoints.Map(app, model);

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

    /// <summary>Exit 2: one KARU713 line per problem at the query's <c>columns</c> in the diagnostic format; the message names
    /// the .sql file, and the line in it when the database gave a position.</summary>
    private static RuntimeStartupException SqlColumnErrors(LoadedModel loaded, IEnumerable<SqlColumnProblem> problems)
    {
        var lines = problems.Select(p =>
        {
            var (file, line, col) = SqlQueryPositions.ColumnsAt(loaded, p.Query.Feature, p.Query.Name);
            var where = p.Line is { } l ? $" (at {p.File}:{l})" : "";
            return new Karu.Model.Diagnostics.Diagnostic(file, line, col, Karu.Model.Diagnostics.Severity.Error,
                Karu.Model.Diagnostics.Codes.SqlColumns, $"sql query '{p.Query.Name}': {p.Message}{where}").ToString();
        }).ToList();
        lines.Add("model has errors; fix them (see `karu validate`) before starting the runtime");
        return new RuntimeStartupException(2, lines);
    }

    /// <summary>Exit 2 with every diagnostic and the line saying to fix the model.</summary>
    private static RuntimeStartupException ModelErrors(IEnumerable<Karu.Model.Diagnostics.Diagnostic> diagnostics)
    {
        var lines = diagnostics.Select(d => d.ToString()).ToList();
        lines.Add("model has errors; fix them (see `karu validate`) before starting the runtime");
        return new RuntimeStartupException(2, lines);
    }
}
