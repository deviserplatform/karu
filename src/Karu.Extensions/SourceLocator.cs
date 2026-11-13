using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace Karu.Extensions;

/// <summary>A place in C# source or a DLL. <see cref="File"/> is an absolute path; <see cref="SourceLocator.Show"/> makes
/// it relative to a model root.</summary>
public sealed record SourceLocation(string File, int Line, int Col);

/// <summary>
/// Finds the source line of an extension class from its portable PDB (design D6, step 5): the first non-hidden sequence
/// point of the class's <c>Calculate</c>, <c>Check</c>, <c>Handle</c>, <c>Resolve</c> or <c>Filter</c> method (any other method of the class when it
/// declares none of them), at column 1. Without a PDB, or without debug information for the class, the location is the DLL at 1:1.
/// </summary>
public sealed class SourceLocator : IDisposable
{
    readonly string _dllPath;
    readonly MetadataReaderProvider? _provider;
    readonly MetadataReader? _reader;

    public SourceLocator(string dllPath, byte[]? pdb)
    {
        ArgumentException.ThrowIfNullOrEmpty(dllPath);
        _dllPath = Path.GetFullPath(dllPath);
        if (pdb is null) return;
        try
        {
            _provider = MetadataReaderProvider.FromPortablePdbStream(new MemoryStream(pdb, writable: false));
            _reader = _provider.GetMetadataReader();
        }
        catch (BadImageFormatException)
        {
            _provider?.Dispose();
            _provider = null;
            _reader = null;
        }
    }

    public SourceLocator(ExtensionAssembly assembly) : this(assembly.DllPath, assembly.Pdb) { }

    /// <summary>The DLL at 1:1.</summary>
    public SourceLocation Dll => new(_dllPath, 1, 1);

    public SourceLocation Locate(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);
        if (_reader is null) return Dll;
        const BindingFlags declared = BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static |
                                      BindingFlags.Public | BindingFlags.NonPublic;
        var methods = type.GetMethods(declared);
        var preferred = methods.Where(IsContractMethod).ToArray();
        IEnumerable<MethodBase> candidates = [.. preferred, .. methods.Except(preferred), .. type.GetConstructors(declared)];
        foreach (var method in candidates)
            if (Locate(method) is { } found) return found;
        return Dll;
    }

    /// <summary><c>Calculate(record)</c>, <c>Check(record)</c>, <c>Handle(record, input)</c> or <c>Handle(record, input, context)</c> (command handler) or
    /// <c>Handle(e)</c> (event subscriber), <c>Resolve(record)</c> (approver resolver) or <c>Filter(context)</c> (row filter).</summary>
    static bool IsContractMethod(MethodInfo m) => m.Name switch
    {
        "Calculate" or "Check" or "Resolve" or "Filter" => m.GetParameters().Length == 1,
        "Handle" => m.GetParameters().Length is 1 or 2 or 3,
        _ => false,
    };

    SourceLocation? Locate(MethodBase method)
    {
        try
        {
            var handle = (MethodDefinitionHandle)MetadataTokens.EntityHandle(method.MetadataToken);
            var info = _reader!.GetMethodDebugInformation(handle.ToDebugInformationHandle());
            foreach (var point in info.GetSequencePoints())
            {
                if (point.IsHidden) continue;
                var name = _reader.GetString(_reader.GetDocument(point.Document).Name);
                return new SourceLocation(Path.GetFullPath(name), point.StartLine, 1);
            }
        }
        catch (Exception e) when (e is BadImageFormatException or InvalidCastException or ArgumentException)
        {
        }
        return null;
    }

    /// <summary>The path as diagnostics print it: relative to <paramref name="modelRoot"/> with forward slashes when it
    /// lies inside it, else the full path.</summary>
    public static string Show(string path, string? modelRoot)
    {
        var full = Path.GetFullPath(path);
        if (modelRoot is not null)
        {
            var relative = Path.GetRelativePath(Path.GetFullPath(modelRoot), full);
            if (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                return relative.Replace('\\', '/');
        }
        return full.Replace('\\', '/');
    }

    public void Dispose() => _provider?.Dispose();
}
