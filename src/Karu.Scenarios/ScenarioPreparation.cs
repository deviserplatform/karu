using System.Diagnostics;
using Karu.Extensions;
using Karu.Model;
using Karu.Model.Diagnostics;
using Karu.Model.Extensions;
using Karu.Model.Scenarios;

namespace Karu.Scenarios;

/// <summary>Loads and fully matches existing extension output once. Never invokes a compiler or deployment selection.</summary>
public static class ScenarioPreparation
{
    public static ScenarioPreparationResult Prepare(string folder, Func<string, string?>? environment = null) =>
        Prepare(ModelLoader.Load(folder), environment);

    public static ScenarioPreparationResult Prepare(LoadedModel loaded, Func<string, string?>? environment = null) =>
        PrepareValidated(loaded, MetamodelBuilder.Build(loaded), environment);

    /// <summary>Reuses the caller's whole-model validation without loading or building the metamodel twice.</summary>
    public static ScenarioPreparationResult PrepareValidated(LoadedModel loaded, BuildResult build, Func<string, string?>? environment = null)
    {
        environment ??= Environment.GetEnvironmentVariable;
        if (build.HasErrors || build.Model == null) return new(null, build.Diagnostics, []);
        if (!build.Model.DataSources.Any(d => d.Dialect == "sqlite"))
            return new(null, build.Diagnostics, [new(new("infra/datasources.yaml", 1, 1), "a declared SQLite data source",
                "Scenario execution is SQLite-only; the model declares no SQLite data source.")]);
        var instances = new List<object>();
        var connectors = new ScenarioConnectors();
        try
        {
            var extensions = ExtensionLoader.Load(loaded, build.Model, build.Notifications, build.Connectors, build.Jobs, build.Identity, instances.Add,
                static _ => "extension initialization failed (details suppressed)", path => RelativePath(loaded.Root, path));
            var diagnostics = ExtensionLoader.Sort(build.Diagnostics.Concat(extensions.Diagnostics));
            if (extensions.HasErrors || extensions.Invoker == null)
            {
                var clean = ScenarioResources.Dispose(instances.Append(connectors));
                return new(null, diagnostics, clean ? [] : [CleanupProblem()]);
            }
            var missing = connectors.Resolve(loaded, build, extensions, environment);
            diagnostics = ExtensionLoader.Sort(diagnostics.Concat(missing));
            if (missing.Count > 0)
            {
                var clean = ScenarioResources.Dispose(instances.Append(connectors));
                return new(null, diagnostics, clean ? [] : [CleanupProblem()]);
            }
            return new(new ScenarioPreparedSuite(loaded, build, extensions, connectors, Array.AsReadOnly(instances.ToArray()), ResolveCommit(loaded.Root, environment)), diagnostics, []);
        }
        catch
        {
            var clean = ScenarioResources.Dispose(instances.Append(connectors));
            return new(null, build.Diagnostics, [new(new("infra/connectors.yaml", 1, 1), "successful scenario preparation",
                clean ? "Scenario extension/configuration preparation failed." : "Scenario preparation and resource cleanup failed.")]);
        }
    }

    static ScenarioMismatch CleanupProblem() => new(new("app.yaml", 1, 1), "released preparation resources", "Scenario preparation resource cleanup failed.");

    static string RelativePath(string root, string path)
    {
        if (!Path.IsPathFullyQualified(path)) return path.Replace('\\', '/');
        var relative = Path.GetRelativePath(root, path).Replace('\\', '/');
        if (relative != ".." && !relative.StartsWith("../", StringComparison.Ordinal)) return relative;
        // PDBs of prebuilt copied fixtures may name the original extension project instead of this model root.
        var normalized = path.Replace('\\', '/');
        var extension = normalized.LastIndexOf("/extensions/", StringComparison.Ordinal);
        return extension >= 0 ? normalized[(extension + 1)..] : Path.GetFileName(path);
    }

    static string ResolveCommit(string root, Func<string, string?> environment)
    {
        if (environment("KARU_MODEL_COMMIT") is { } supplied && !string.IsNullOrWhiteSpace(supplied)) return supplied.Trim();
        var head = Git("rev-parse", "HEAD")?.Trim();
        if (string.IsNullOrEmpty(head)) return "scenario-local";
        var status = Git("status", "--porcelain", "--", ".");
        return status == null ? "scenario-local" : status.Trim().Length == 0 ? head : head + "-dirty";

        string? Git(params string[] args)
        {
            try
            {
                var start = new ProcessStartInfo("git") { WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
                foreach (var arg in args) start.ArgumentList.Add(arg);
                using var process = Process.Start(start);
                if (process == null) return null;
                var output = process.StandardOutput.ReadToEndAsync();
                var error = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(TimeSpan.FromSeconds(5))) { process.Kill(entireProcessTree: true); return null; }
                process.WaitForExit();
                _ = error.GetAwaiter().GetResult();
                return process.ExitCode == 0 ? output.GetAwaiter().GetResult() : null;
            }
            catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception) { return null; }
        }
    }
}

public sealed class ScenarioPreparedSuite : IDisposable
{
    bool _disposed;
    readonly List<ScenarioContext> _contexts = [];
    readonly IReadOnlyList<object> _instances;
    internal ExtensionLoadResult Extensions { get; }
    internal ScenarioConnectors Connectors { get; }
    public LoadedModel Loaded { get; }
    public BuildResult Build { get; }
    public Karu.Metamodel.AppModel Model => Build.Model!;
    public IReadOnlyList<ScenarioCase> Cases { get; }
    public string ModelCommit { get; }

    internal ScenarioPreparedSuite(LoadedModel loaded, BuildResult build, ExtensionLoadResult extensions, ScenarioConnectors connectors, IReadOnlyList<object> instances, string commit)
    {
        Loaded = loaded;
        Build = build;
        Extensions = extensions;
        Connectors = connectors;
        _instances = instances;
        ModelCommit = commit;
        Cases = Array.AsReadOnly(loaded.Features.SelectMany(f => f.ScenarioSuite?.Cases ?? []).ToArray());
    }

    public ScenarioContext OpenCase(ScenarioCase scenario, Func<Karu.Extensions.Sdk.IExtensionInvoker, Karu.Extensions.Sdk.IExtensionInvoker>? decorate = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!Cases.Any(c => ReferenceEquals(c, scenario))) throw new ArgumentException("The scenario must belong to this prepared suite.", nameof(scenario));
        var context = ScenarioContext.Create(this, scenario, decorate);
        _contexts.Add(context);
        return context;
    }

    internal void Release(ScenarioContext context) => _contexts.Remove(context);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        var clean = ScenarioResources.Dispose(new object[] { Connectors }.Concat(_instances).Concat(_contexts));
        _contexts.Clear();
        if (!clean) throw new ScenarioFailure(ScenarioPhase.Cleanup, new(new("app.yaml", 1, 1), "released preparation resources", "Scenario preparation resource cleanup failed."));
    }
}

internal static class ScenarioResources
{
    public static bool Dispose(IEnumerable<object> resources)
    {
        var clean = true;
        foreach (var resource in resources.Distinct(ReferenceEqualityComparer.Instance).Reverse())
            try
            {
                if (resource is IAsyncDisposable asynchronous) asynchronous.DisposeAsync().AsTask().GetAwaiter().GetResult();
                else if (resource is IDisposable disposable) disposable.Dispose();
            }
            catch { clean = false; }
        return clean;
    }
}
