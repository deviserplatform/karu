using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Karu.Sdk;

namespace Karu.Runtime;

public sealed class ExtensionLoadException(IReadOnlyList<string> errors)
    : Exception("Extension load failed:\n  " + string.Join("\n  ", errors))
{
    public IReadOnlyList<string> Errors { get; } = errors;
}

/// <summary>
/// Collectible load context for extension assemblies. Karu.Sdk is shared with the host (Default context) so
/// IExtension/Record have one identity on both sides. Assemblies are loaded from bytes, so the DLL file is not
/// locked and can be rebuilt while loaded (needed for hot reload on Windows).
/// </summary>
sealed class ExtensionLoadContext(string mainAssemblyPath, bool collectible)
    : AssemblyLoadContext("karu-extensions:" + Path.GetFileName(mainAssemblyPath), collectible)
{
    static readonly HashSet<string> Shared = new(StringComparer.OrdinalIgnoreCase) { "Karu.Sdk" };
    readonly AssemblyDependencyResolver _resolver = new(mainAssemblyPath);

    protected override Assembly? Load(AssemblyName name)
    {
        if (name.Name is null || Shared.Contains(name.Name)) return null; // fall back to Default
        var path = _resolver.ResolveAssemblyToPath(name);
        return path is null ? null : LoadFromBytes(path);
    }

    public Assembly LoadFromBytes(string path)
    {
        using var dll = new MemoryStream(File.ReadAllBytes(path));
        var pdbPath = Path.ChangeExtension(path, ".pdb");
        using var pdb = File.Exists(pdbPath) ? new MemoryStream(File.ReadAllBytes(pdbPath)) : null;
        return LoadFromStream(dll, pdb);
    }
}

/// <summary>Validated set of extension instances, keyed by contract name.</summary>
public sealed class ExtensionSet
{
    readonly Dictionary<string, IExtension> _byContract;
    AssemblyLoadContext? _alc;

    internal ExtensionSet(Dictionary<string, IExtension> byContract, AssemblyLoadContext alc)
    {
        _byContract = byContract;
        _alc = alc;
    }

    public IReadOnlyCollection<string> Contracts => _byContract.Keys;

    public IExtension Get(string contract) =>
        _byContract.TryGetValue(contract ?? "", out var e) ? e : throw new KeyNotFoundException($"No extension loaded for contract '{contract}'.");

    /// <summary>Drops every reference and starts unloading the collectible context. Returns a weak handle to check collection.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public WeakReference Unload()
    {
        var alc = _alc ?? throw new InvalidOperationException("Already unloaded.");
        var weak = new WeakReference(alc);
        _byContract.Clear();
        _alc = null;
        alc.Unload();
        return weak;
    }
}

public static class ExtensionLoader
{
    /// <summary>Loads one extension assembly and validates it against every contract in the model. Fails at load, not at call.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static ExtensionSet Load(AppModel model, string assemblyPath, bool collectible = true)
    {
        var alc = new ExtensionLoadContext(Path.GetFullPath(assemblyPath), collectible);
        try
        {
            var assembly = alc.LoadFromBytes(Path.GetFullPath(assemblyPath));
            var found = Discover(model, assembly, out var errors);
            if (errors.Count > 0) throw new ExtensionLoadException(errors);
            return new ExtensionSet(found, alc);
        }
        catch when (collectible)
        {
            alc.Unload();
            throw;
        }
    }

    static Dictionary<string, IExtension> Discover(AppModel model, Assembly assembly, out List<string> errors)
    {
        errors = [];
        var found = new Dictionary<string, IExtension>(StringComparer.Ordinal);
        var types = assembly.GetTypes().Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IExtension).IsAssignableFrom(t));

        foreach (var type in types)
        {
            var attr = type.GetCustomAttribute<KaruContractAttribute>(inherit: true);
            if (attr is null) { errors.Add($"{type.FullName} implements an extension interface but has no [KaruContract]."); continue; }
            if (!model.Contracts.TryGetValue(attr.Name, out var spec)) { errors.Add($"{type.FullName} implements contract '{attr.Name}', which the model does not declare."); continue; }
            if (found.TryGetValue(spec.Name, out var existing)) { errors.Add($"Contract '{spec.Name}' has two implementations: {existing.GetType().FullName} and {type.FullName}."); continue; }

            IExtension instance;
            try { instance = (IExtension)Activator.CreateInstance(type)!; }
            catch (Exception e) { errors.Add($"{type.FullName} could not be created: {e.GetBaseException().Message}"); continue; }

            var before = errors.Count;
            if (instance.Kind != spec.Kind)
                errors.Add($"{type.FullName} implements contract '{spec.Name}' as a {Lower(instance.Kind)}, but the model declares it as a {Lower(spec.Kind)}.");
            if (instance.InputEntity is not null && instance.InputEntity != spec.Input)
                errors.Add($"{type.FullName} takes {instance.InputEntity}, but contract '{spec.Name}' takes {spec.Input}.");
            if (instance is ICalculation calc && spec.Kind == ExtensionKind.Calculation && calc.OutputType != spec.OutputClrType)
                errors.Add($"{type.FullName} returns {calc.OutputType.Name}, but contract '{spec.Name}' declares output '{spec.Output}' ({spec.OutputClrType?.Name}).");
            if (errors.Count == before) found.Add(spec.Name, instance);
            else found.TryAdd(spec.Name, instance); // keep for duplicate detection; the whole load fails anyway
        }

        foreach (var spec in model.Contracts.Values.Where(c => !found.ContainsKey(c.Name)))
            errors.Add($"Contract '{spec.Name}' ({Lower(spec.Kind)}) has no implementation in {assembly.GetName().Name}.");
        return found;
    }

    static string Lower(ExtensionKind k) => k.ToString().ToLowerInvariant();
}
