using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Karu.Runtime;
using Karu.Sdk;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace Karu.Extensions.Tests;

static class Spike
{
    static string Meta(string key) => typeof(Spike).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == key).Value!;

    public static string Root => Meta("SpikeRoot");
    public static string Configuration => Meta("Configuration");
    public static string ModelRoot => Path.Combine(Root, "model");

    public static string ExtensionDll(string project) =>
        Path.Combine(Root, "extensions", project, "bin", Configuration, "net10.0", project + ".dll");

    public static string HostDll =>
        Path.Combine(Root, "src", "Karu.ExtensionHost", "bin", Configuration, "net10.0", "Karu.ExtensionHost.dll");

    static readonly Lazy<AppModel> _model = new(() => AppModel.LoadDirectory(ModelRoot));
    public static AppModel Model => _model.Value;

    public static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    public const string OrderWithTwoLines = """
        {
          "number": "SO-1001", "customer": "C-1", "status": "Draft",
          "lines": [
            { "product": "P-1", "quantity": 2, "unitPrice": 9.99 },
            { "product": "P-2", "quantity": 3, "unitPrice": 1234567890123456.78 }
          ]
        }
        """;
    // 2 * 9.99 + 3 * 1234567890123456.78 = 3703703670370390.32 (exact in decimal, not representable in double)
    public const decimal OrderWithTwoLinesTotal = 3703703670370390.32m;

    public const string OrderWithoutLines = """{ "number": "SO-1002", "customer": "C-1", "status": "Draft", "lines": [] }""";

    /// <summary>Compiles C# source into an extension DLL on disk (used for failure fixtures and hot reload).</summary>
    public static string Compile(string assemblyName, string source, string? dir = null)
    {
        dir ??= Path.Combine(Path.GetTempPath(), "karu-ext-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var refs = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(p => MetadataReference.CreateFromFile(p))
            .Append(MetadataReference.CreateFromFile(typeof(Record).Assembly.Location))
            .GroupBy(r => Path.GetFileName(r.Display)).Select(g => g.First());
        var compilation = CSharpCompilation.Create(assemblyName,
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Latest))],
            refs, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        var path = Path.Combine(dir, assemblyName + ".dll");
        using (var fs = File.Create(path))
        {
            var result = compilation.Emit(fs);
            if (!result.Success)
                throw new InvalidOperationException(string.Join("\n", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        }
        return path;
    }

    /// <summary>Loads, invokes and unloads inside a non-inlined frame so no stack slot keeps the ALC alive.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static (decimal total, WeakReference alc) LoadInvokeUnload(string dll, string orderJson)
    {
        var set = ExtensionLoader.Load(Model, dll);
        var total = new InProcessInvoker(Model, set).InvokeAsync("OrderTotal", Json(orderJson)).Result.ValueAs<decimal>();
        return (total, set.Unload());
    }

    public static bool WaitForCollection(WeakReference weak)
    {
        for (var i = 0; weak.IsAlive && i < 20; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        return !weak.IsAlive;
    }
}
