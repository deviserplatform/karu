using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.Loader;
using Karu.Extensions.Sdk;

namespace Karu.Extensions;

/// <summary>An extension assembly with what matching needs: its types, the DLL path and the portable PDB bytes (null
/// when there is none), for <see cref="SourceLocator"/>.</summary>
public sealed class ExtensionAssembly
{
    public ExtensionAssembly(Assembly assembly, string dllPath, byte[]? pdb)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentException.ThrowIfNullOrEmpty(dllPath);
        Assembly = assembly;
        DllPath = Path.GetFullPath(dllPath);
        Pdb = pdb;
        Types = ExtensionAssemblyLoader.TypesOf(assembly);
    }

    /// <summary>An assembly already loaded in the caller's context (e.g. a test project's reference): no load context,
    /// the DLL is <see cref="Assembly.Location"/>, and the PDB is read from beside it when present.</summary>
    [UnconditionalSuppressMessage("SingleFile", "IL3000:Avoid accessing Assembly file path when publishing as a single file",
        Justification = "Only test hosts call this, with assemblies loaded from files; an empty Location is refused below. The single-file CLI and runtime load extensions through Load.")]
    public static ExtensionAssembly FromLoaded(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        if (string.IsNullOrEmpty(assembly.Location))
            throw new ArgumentException($"Assembly {assembly.GetName().Name} was not loaded from a file.", nameof(assembly));
        var pdb = Path.ChangeExtension(assembly.Location, ".pdb");
        return new ExtensionAssembly(assembly, assembly.Location, File.Exists(pdb) ? File.ReadAllBytes(pdb) : null);
    }

    public Assembly Assembly { get; }
    /// <summary>The assembly's simple name, e.g. Catalogue.Extensions (the project name).</summary>
    public string Name => Assembly.GetName().Name!;
    /// <summary>The absolute path of the DLL it was loaded from.</summary>
    public string DllPath { get; }
    public byte[]? Pdb { get; }
    /// <summary>Every type of the assembly, read once (a missing dependency fails here, not later).</summary>
    public IReadOnlyList<Type> Types { get; }
}

/// <summary>An extension DLL that could not be loaded (design D6). <see cref="Exception.Message"/> is the reason.</summary>
public sealed class ExtensionLoadException(string dllPath, string message, Exception? inner = null) : Exception(message, inner)
{
    public string DllPath { get; } = dllPath;
}

/// <summary>
/// Loads extension DLLs (design D6, step 3): one non-collectible <see cref="AssemblyLoadContext"/> per DLL. The DLL and
/// its PDB are read into memory, so the files are never locked. <c>Karu.Extensions.Sdk</c> resolves to the host's copy,
/// so SDK types have one identity. Other dependencies resolve through <see cref="AssemblyDependencyResolver"/> on the DLL
/// path; the shared framework comes from the default context.
/// </summary>
public static class ExtensionAssemblyLoader
{
    static readonly Assembly Sdk = typeof(EntityRecord).Assembly;

    /// <summary>Loads <paramref name="dllPath"/> and reads its types. Throws <see cref="ExtensionLoadException"/> when it
    /// is not a .NET assembly, cannot be read, or a dependency is missing.</summary>
    public static ExtensionAssembly Load(string dllPath)
    {
        ArgumentException.ThrowIfNullOrEmpty(dllPath);
        dllPath = Path.GetFullPath(dllPath);
        try
        {
            var dll = File.ReadAllBytes(dllPath);
            var pdbPath = Path.ChangeExtension(dllPath, ".pdb");
            var pdb = File.Exists(pdbPath) ? File.ReadAllBytes(pdbPath) : null;
            var context = new ExtensionLoadContext(dllPath);
            using var dllStream = new MemoryStream(dll, writable: false);
            using var pdbStream = pdb is null ? null : new MemoryStream(pdb, writable: false);
            var assembly = context.LoadFromStream(dllStream, pdbStream);
            return new ExtensionAssembly(assembly, dllPath, pdb);
        }
        catch (Exception e) when (e is BadImageFormatException or FileLoadException or FileNotFoundException
                                      or ReflectionTypeLoadException or IOException or TypeLoadException)
        {
            throw new ExtensionLoadException(dllPath, Reason(e), e);
        }
    }

    internal static IReadOnlyList<Type> TypesOf(Assembly assembly) => assembly.GetTypes();

    static string Reason(Exception e) =>
        e is ReflectionTypeLoadException r && r.LoaderExceptions.FirstOrDefault(x => x is not null) is { } first
            ? first.Message
            : e.Message;

    sealed class ExtensionLoadContext : AssemblyLoadContext
    {
        readonly AssemblyDependencyResolver? _resolver;

        public ExtensionLoadContext(string dllPath) : base("karu-extension:" + Path.GetFileNameWithoutExtension(dllPath), isCollectible: false)
        {
            try { _resolver = new AssemblyDependencyResolver(dllPath); }
            catch (InvalidOperationException) { _resolver = null; }
        }

        protected override Assembly? Load(AssemblyName name)
        {
            if (string.Equals(name.Name, Sdk.GetName().Name, StringComparison.Ordinal)) return Sdk;
            var path = _resolver?.ResolveAssemblyToPath(name);
            if (path is null) return null;
            using var stream = new MemoryStream(File.ReadAllBytes(path), writable: false);
            return LoadFromStream(stream);
        }

        protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
        {
            var path = _resolver?.ResolveUnmanagedDllToPath(unmanagedDllName);
            return path is null ? IntPtr.Zero : LoadUnmanagedDllFromPath(path);
        }
    }
}
