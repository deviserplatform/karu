using Karu.Extensions;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using Karu.Metamodel.Infra;
using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Extensions;

/// <summary>An extension project found under <c>extensions/</c>. <see cref="ProjectFile"/> is relative to the model root
/// (e.g. <c>extensions/Catalogue.Extensions/Catalogue.Extensions.csproj</c>); <see cref="Folder"/> and
/// <see cref="Dll"/> are absolute. <see cref="Dll"/> is the build output chosen for loading, null when not built.</summary>
public sealed record ExtensionProject(string Name, string Folder, string ProjectFile, string? Dll);

/// <summary>The outcome of <see cref="ExtensionLoader.Load"/>. <see cref="Invoker"/> is null when there are errors.</summary>
public sealed record ExtensionLoadResult(IReadOnlyList<Diagnostic> Diagnostics, IExtensionInvoker? Invoker)
{
    /// <summary>The extension projects discovered, in folder order.</summary>
    public IReadOnlyList<ExtensionProject> Projects { get; init; } = [];

    /// <summary>The channel adapters of the binding by channel name; built-in adapters (<c>InAppChannel</c>,
    /// <c>LogChannel</c>) are not listed. Empty when there are errors.</summary>
    public IReadOnlyDictionary<string, INotificationChannel> Channels { get; init; } = new Dictionary<string, INotificationChannel>();

    /// <summary>The bound port adapters by qualified port name (e.g. <c>Customers.TaxRegistry</c>); empty without bindings
    /// and when there are errors.</summary>
    public IReadOnlyDictionary<string, BoundAdapter> Ports { get; init; } = new Dictionary<string, BoundAdapter>();

    /// <summary>The matched contracts, so the runtime can build <c>new InProcessInvoker(Contracts, gateway)</c>; empty when
    /// there are errors.</summary>
    public IReadOnlyList<BoundContract> Contracts { get; init; } = [];

    /// <summary>The bound job classes by contract name (e.g. <c>RefreshPremiumFlags</c>); empty without job contracts and
    /// when there are errors. <see cref="BoundJob.Type"/> comes from the extension's load context.</summary>
    public IReadOnlyDictionary<string, BoundJob> Jobs { get; init; } = new Dictionary<string, BoundJob>();

    /// <summary>The one instance of the <c>claimMapping</c> adapter (a class deriving from the SDK's <c>IdentityAdapter</c>);
    /// null without a provider, without <c>claimMapping</c> and when there are errors.</summary>
    public IdentityAdapter? IdentityAdapter { get; init; }

    public bool HasErrors => Diagnostics.Any(d => d.Severity == Severity.Error);
}

/// <summary>
/// Discovers, loads and matches the model's extension projects (design D6) and reports KARU911–920. Karu never builds
/// them: it loads the newer of <c>bin/Debug/net10.0/&lt;P&gt;.dll</c> and <c>bin/Release/net10.0/&lt;P&gt;.dll</c>.
/// All kinds, including approver resolvers with inherited bindings, use the shared matcher and source locator;
/// resolver usage warnings are handled by model semantic validation, not by implementation discovery.
/// </summary>
public static class ExtensionLoader
{
    const string Tfm = "net10.0";

    /// <summary>Discovers, loads and matches the extensions of a model without errors. Diagnostics come back sorted
    /// like the loader's (<see cref="Sort"/>); the invoker holds every matched contract when there are no errors.</summary>
    public static ExtensionLoadResult Load(LoadedModel loaded, AppModel model) => Load(loaded, model, NotificationBindingDef.Default);

    /// <summary>Like <see cref="Load(LoadedModel, AppModel)"/>, and binds the adapters of <paramref name="binding"/> after
    /// contract matching (KARU928 at the adapter in <c>infra/notifications.yaml</c>); the bound instances are in
    /// <see cref="ExtensionLoadResult.Channels"/>.</summary>
    public static ExtensionLoadResult Load(LoadedModel loaded, AppModel model, NotificationBindingDef binding) =>
        Load(loaded, model, binding, ConnectorBindingDef.Empty);

    /// <summary>Like <see cref="Load(LoadedModel, AppModel, NotificationBindingDef)"/>, and binds the ports of
    /// <paramref name="connectors"/> to adapter classes after the channels (KARU931 at the <c>adapter</c> value or the binding
    /// key in <c>infra/connectors.yaml</c>, KARU932 at the adapter class source); the bound adapters are in
    /// <see cref="ExtensionLoadResult.Ports"/> and the matched contracts in <see cref="ExtensionLoadResult.Contracts"/>.
    /// A model without bindings needs no assembly for ports.</summary>
    public static ExtensionLoadResult Load(LoadedModel loaded, AppModel model, NotificationBindingDef binding, ConnectorBindingDef connectors) =>
        Load(loaded, model, binding, connectors, JobBindingDef.Empty);

    /// <summary>Like <see cref="Load(LoadedModel, AppModel, NotificationBindingDef, ConnectorBindingDef)"/>, and binds the
    /// job contracts of <paramref name="jobs"/> to classes deriving from <c>ScheduledJob</c> after the ports (KARU933 at the
    /// contract key in <c>infra/jobs.yaml</c>); the bound jobs are in <see cref="ExtensionLoadResult.Jobs"/>. A model
    /// without job contracts needs no assembly for jobs.</summary>
    public static ExtensionLoadResult Load(LoadedModel loaded, AppModel model, NotificationBindingDef binding, ConnectorBindingDef connectors, JobBindingDef jobs) =>
        Load(loaded, model, binding, connectors, jobs, null);

    /// <summary>Like <see cref="Load(LoadedModel, AppModel, NotificationBindingDef, ConnectorBindingDef, JobBindingDef)"/>, and
    /// binds <c>claimMapping</c> of <paramref name="identity"/> to a class deriving from <c>IdentityAdapter</c> after the jobs
    /// (KARU934 at <c>claimMapping</c> in <c>infra/identity.yaml</c>); the instance is in
    /// <see cref="ExtensionLoadResult.IdentityAdapter"/>. A null identity, or a provider without <c>claimMapping</c>, needs no
    /// assembly for it.</summary>
    public static ExtensionLoadResult Load(LoadedModel loaded, AppModel model, NotificationBindingDef binding, ConnectorBindingDef connectors, JobBindingDef jobs, IdentityDef? identity)
        => Load(loaded, model, binding, connectors, jobs, identity, null);

    /// <summary>Reports all constructed instances to the caller for cleanup even when matching fails or throws.
    /// The callback must not throw and takes lifetime ownership; existing overloads retain their original behavior.</summary>
    public static ExtensionLoadResult Load(LoadedModel loaded, AppModel model, NotificationBindingDef binding, ConnectorBindingDef connectors, JobBindingDef jobs, IdentityDef? identity, Action<object>? onCreated,
        Func<Exception, string>? describeException = null, Func<string, string>? displayPath = null)
    {
        ArgumentNullException.ThrowIfNull(loaded);
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(connectors);
        ArgumentNullException.ThrowIfNull(jobs);
        var diagnostics = new List<Diagnostic>();
        var projects = Discover(loaded.Root, diagnostics);

        var assemblies = new List<ExtensionAssembly>();
        var complete = true;
        foreach (var project in projects)
        {
            if (project.Dll is null) { complete = false; continue; }
            try
            {
                assemblies.Add(ExtensionAssemblyLoader.Load(project.Dll));
            }
            catch (ExtensionLoadException e)
            {
                complete = false;
                var dll = Show(loaded.Root, project.Dll);
                diagnostics.Add(Diagnostic.FileError(dll, Codes.ExtensionLoadFailed, $"{dll} could not be loaded: {describeException?.Invoke(e) ?? e.Message}"));
            }
        }

        // A project that is not built or not loadable may hold the missing implementations: no KARU915 then.
        var match = ContractMatcher.Match(model, assemblies, requireAll: complete, onCreated, describeException);
        diagnostics.AddRange(match.Problems.Select(p =>
        {
            var diagnostic = Diagnose(p, loaded);
            if (displayPath != null)
                foreach (var file in new[] { p.Location?.File, p.FirstLocation?.File }.OfType<string>())
                    diagnostic = diagnostic with { Message = diagnostic.Message.Replace(Show(loaded.Root, file), displayPath(file), StringComparison.Ordinal) };
            return diagnostic;
        }));

        var channels = ChannelMatcher.Match(binding, assemblies, requireAll: complete, onCreated, describeException);
        diagnostics.AddRange(channels.Problems.Select(p => Diagnose(p, loaded)));

        var ports = PortAdapterMatcher.Match(model, connectors, assemblies, requireAll: complete, onCreated, describeException);
        diagnostics.AddRange(ports.Problems.Select(p => Diagnose(p, loaded)));

        var jobMatch = JobMatcher.Match(jobs, assemblies, requireAll: complete, onCreated, describeException);
        diagnostics.AddRange(jobMatch.Problems.Select(p => Diagnose(p, loaded)));

        var adapter = IdentityAdapterMatcher.Match(identity, assemblies, requireAll: complete, onCreated, describeException);
        diagnostics.AddRange(adapter.Problems.Select(p => Diagnose(p, loaded)));

        var sorted = Sort(displayPath == null ? diagnostics : diagnostics.Select(d => d with { File = displayPath(d.File) }));
        var failed = sorted.Any(d => d.Severity == Severity.Error);
        var invoker = failed ? null : new InProcessInvoker(match.Bound);
        return new ExtensionLoadResult(sorted, invoker)
        {
            Projects = projects,
            Channels = failed ? new Dictionary<string, INotificationChannel>() : channels.Bound,
            Ports = failed ? new Dictionary<string, BoundAdapter>() : ports.Bound,
            Contracts = failed ? [] : match.Bound,
            Jobs = failed ? new Dictionary<string, BoundJob>() : jobMatch.Bound,
            IdentityAdapter = failed ? null : adapter.Adapter,
        };
    }

    /// <summary>
    /// Finds the extension projects under <c>&lt;modelRoot&gt;/extensions</c> in ordinal folder order and chooses each
    /// one's DLL. Adds KARU911 (a folder without its project file, a file under extensions/), KARU912 (not built) and
    /// KARU913 (a DLL older than the newest .cs or .csproj outside bin/ and obj/) to <paramref name="diagnostics"/>.
    /// Folders ending in <c>.Tests</c> are skipped. A model without <c>extensions/</c> has no projects.
    /// </summary>
    public static IReadOnlyList<ExtensionProject> Discover(string modelRoot, List<Diagnostic> diagnostics)
    {
        ArgumentNullException.ThrowIfNull(modelRoot);
        ArgumentNullException.ThrowIfNull(diagnostics);
        modelRoot = Path.GetFullPath(modelRoot);
        var dir = Path.Combine(modelRoot, "extensions");
        var projects = new List<ExtensionProject>();
        if (!Directory.Exists(dir)) return projects;

        foreach (var file in Directory.GetFiles(dir).OrderBy(x => x, StringComparer.Ordinal))
        {
            var shown = Show(modelRoot, file);
            diagnostics.Add(Diagnostic.FileWarning(shown, Codes.ExtensionFolder, $"{shown} is ignored: extensions/ holds project folders only"));
        }
        foreach (var folder in Directory.GetDirectories(dir).OrderBy(x => x, StringComparer.Ordinal))
        {
            var name = Path.GetFileName(folder);
            if (name.EndsWith(".Tests", StringComparison.Ordinal)) continue;
            var shownFolder = Show(modelRoot, folder);
            var csproj = Path.Combine(folder, name + ".csproj");
            if (!File.Exists(csproj))
            {
                diagnostics.Add(Diagnostic.FileWarning(shownFolder, Codes.ExtensionFolder,
                    $"{shownFolder} is ignored: an extension project folder holds {name}.csproj"));
                continue;
            }
            var projectFile = Show(modelRoot, csproj);
            var hint = $"run dotnet build extensions/{name}";
            var dll = ChooseDll(folder, name);
            if (dll is null)
            {
                diagnostics.Add(Diagnostic.FileError(projectFile, Codes.ExtensionNotBuilt,
                    $"extension project {name} is not built (no bin/Debug or bin/Release {Tfm} {name}.dll); {hint}"));
            }
            else if (NewestSource(folder) is { } source && source.LastWriteTimeUtc > File.GetLastWriteTimeUtc(dll))
            {
                diagnostics.Add(Diagnostic.FileWarning(projectFile, Codes.ExtensionStale,
                    $"{Show(folder, dll)} is older than {Show(folder, source.FullName)}; {hint}"));
            }
            projects.Add(new ExtensionProject(name, folder, projectFile, dll));
        }
        return projects;
    }

    /// <summary>The newer of the Debug and Release DLL (Debug on a tie), or null when neither exists.</summary>
    static string? ChooseDll(string folder, string name)
    {
        var debug = Path.Combine(folder, "bin", "Debug", Tfm, name + ".dll");
        var release = Path.Combine(folder, "bin", "Release", Tfm, name + ".dll");
        bool hasDebug = File.Exists(debug), hasRelease = File.Exists(release);
        if (hasDebug && hasRelease)
            return File.GetLastWriteTimeUtc(release) > File.GetLastWriteTimeUtc(debug) ? release : debug;
        return hasDebug ? debug : hasRelease ? release : null;
    }

    /// <summary>The newest .cs or .csproj under the project folder, skipping bin/ and obj/ folders at any depth.</summary>
    static FileInfo? NewestSource(string folder)
    {
        FileInfo? newest = null;
        var pending = new Stack<DirectoryInfo>([new DirectoryInfo(folder)]);
        while (pending.Count > 0)
        {
            var d = pending.Pop();
            foreach (var f in d.EnumerateFiles())
                if (f.Extension is ".cs" or ".csproj" && (newest is null || f.LastWriteTimeUtc > newest.LastWriteTimeUtc))
                    newest = f;
            foreach (var sub in d.EnumerateDirectories())
                if (sub.Name is not ("bin" or "obj")) pending.Push(sub);
        }
        return newest;
    }

    /// <summary>
    /// The diagnostic for a match problem: KARU915 at the contract's name in its feature's app file (the file at 1:1
    /// when the key cannot be found), every other kind at the class's source location (relative to the model root
    /// when inside it). The message is <see cref="MatchProblem.Message"/>.
    /// </summary>
    public static Diagnostic Diagnose(MatchProblem problem, LoadedModel loaded)
    {
        ArgumentNullException.ThrowIfNull(problem);
        ArgumentNullException.ThrowIfNull(loaded);
        var message = problem.Message(loaded.Root);
        var code = problem.Kind switch
        {
            MatchProblemKind.NotImplemented => Codes.ContractNotImplemented,
            MatchProblemKind.UnknownContract => Codes.UnknownContract,
            MatchProblemKind.WrongKind => Codes.ContractKind,
            MatchProblemKind.WrongOutput => Codes.ContractOutput,
            MatchProblemKind.Duplicate => Codes.DuplicateImplementation,
            _ => Codes.UnusableImplementation,
        };
        if (problem.Kind == MatchProblemKind.NotImplemented)
        {
            var (feature, name) = Split(problem.Contract!, loaded);
            var app = loaded.Features.FirstOrDefault(f => f.Folder == feature)?.App;
            var key = ((app?.Root as YMap)?["contracts"] as YMap)?.KeyOf(name);
            return key is not null
                ? Diagnostic.Error(key, code, message)
                : Diagnostic.FileError(app?.Path ?? "app.yaml", code, message);
        }
        var at = problem.Location!;
        return new Diagnostic(Show(loaded.Root, at.File), at.Line, at.Col, Severity.Error, code, message);
    }

    /// <summary>The KARU928 diagnostic of a channel problem, at the <c>adapter</c> value of the channel in
    /// <c>infra/notifications.yaml</c> (the file at 1:1 when it cannot be found).</summary>
    public static Diagnostic Diagnose(ChannelProblem problem, LoadedModel loaded)
    {
        ArgumentNullException.ThrowIfNull(problem);
        ArgumentNullException.ThrowIfNull(loaded);
        var file = loaded.Notifications;
        var channels = (file?.Root as YMap)?["channels"] as YMap;
        var adapter = (channels?[problem.Channel] as YMap)?["adapter"];
        return adapter is not null
            ? Diagnostic.Error(adapter, Codes.ChannelAdapter, problem.Message)
            : Diagnostic.FileError(file?.Path ?? "infra/notifications.yaml", Codes.ChannelAdapter, problem.Message);
    }

    /// <summary>The diagnostic of a port problem: KARU932 at the adapter class source (relative to the model root when inside
    /// it; the DLL at 1:1 without a PDB), KARU931 for a missing setting at the binding key in <c>infra/connectors.yaml</c>, any
    /// other KARU931 at the <c>adapter</c> value (the file at 1:1 when it cannot be found).</summary>
    public static Diagnostic Diagnose(PortProblem problem, LoadedModel loaded)
    {
        ArgumentNullException.ThrowIfNull(problem);
        ArgumentNullException.ThrowIfNull(loaded);
        if (problem.IsOperationProblem)
        {
            var at = problem.Location!;
            return new Diagnostic(Show(loaded.Root, at.File), at.Line, at.Col, Severity.Error, Codes.AdapterOperation, problem.Message);
        }
        var file = loaded.Connectors;
        var binding = (file?.Root as YMap)?["bindings"] as YMap;
        var written = binding?.Entries.Select(e => e.Key.Value).FirstOrDefault(k => k == problem.Port);
        var node = written is null ? null
            : problem.Kind == PortProblemKind.MissingSetting ? binding!.KeyOf(written) : (binding![written] as YMap)?["adapter"];
        return node is not null
            ? Diagnostic.Error(node, Codes.PortAdapter, problem.Message)
            : Diagnostic.FileError(file?.Path ?? "infra/connectors.yaml", Codes.PortAdapter, problem.Message);
    }

    /// <summary>The KARU933 diagnostic of a job problem, at the contract key in <c>infra/jobs.yaml</c> (the file at 1:1 when
    /// it cannot be found).</summary>
    public static Diagnostic Diagnose(JobProblem problem, LoadedModel loaded)
    {
        ArgumentNullException.ThrowIfNull(problem);
        ArgumentNullException.ThrowIfNull(loaded);
        var file = loaded.Jobs;
        var key = (file?.Root as YMap)?["contracts"] is YMap contracts ? contracts.KeyOf(problem.Contract) : null;
        return key is not null
            ? Diagnostic.Error(key, Codes.JobClass, problem.Message)
            : Diagnostic.FileError(file?.Path ?? "infra/jobs.yaml", Codes.JobClass, problem.Message);
    }

    /// <summary>The KARU934 diagnostic of an adapter problem, at the <c>claimMapping</c> value in <c>infra/identity.yaml</c> (the
    /// file at 1:1 when it cannot be found).</summary>
    public static Diagnostic Diagnose(IdentityAdapterProblem problem, LoadedModel loaded)
    {
        ArgumentNullException.ThrowIfNull(problem);
        ArgumentNullException.ThrowIfNull(loaded);
        var node = IdentityPositions.ProviderValue(loaded, "claimMapping");
        return node is not null
            ? Diagnostic.Error(node, Codes.IdentityAdapterClass, problem.Message)
            : Diagnostic.FileError(loaded.Identity?.Path ?? IdentityPositions.File, Codes.IdentityAdapterClass, problem.Message);
    }

    /// <summary>Sorts and de-duplicates diagnostics as the loader does: file (ordinal), line, column, code.</summary>
    public static IReadOnlyList<Diagnostic> Sort(IEnumerable<Diagnostic> diagnostics) =>
        diagnostics.Distinct()
            .OrderBy(x => x.File, StringComparer.Ordinal).ThenBy(x => x.Line).ThenBy(x => x.Col).ThenBy(x => x.Code, StringComparer.Ordinal)
            .ToList();

    /// <summary>The feature folder and contract name of a qualified contract (the folder whose PascalCase matches).</summary>
    static (string? Feature, string Name) Split(string qualified, LoadedModel loaded)
    {
        var dot = qualified.LastIndexOf('.');
        var pascal = qualified[..dot];
        var folder = loaded.Features.FirstOrDefault(f => Naming.PascalCase(f.Folder) == pascal)?.Folder;
        return (folder, qualified[(dot + 1)..]);
    }

    static string Show(string root, string path) => SourceLocator.Show(path, root);
}
