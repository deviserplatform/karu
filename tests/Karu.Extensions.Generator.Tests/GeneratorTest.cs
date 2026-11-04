using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using Karu.Extensions.Sdk;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace Karu.Extensions.Generator.Tests;

internal sealed class ModelText(string path, string? content) : AdditionalText
{
    public override string Path { get; } = path;
    public override SourceText? GetText(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return content is null ? null : SourceText.From(content, Encoding.UTF8);
    }
}

internal static class GeneratorTest
{
    static readonly CSharpParseOptions ParseOptions = new(LanguageVersion.Preview);
    static readonly MetadataReference[] References = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator).Append(typeof(EntityRecord).Assembly.Location)
        .Distinct(StringComparer.Ordinal).Select(p => MetadataReference.CreateFromFile(p)).ToArray();

    internal static CSharpCompilation Compilation(string source = "") => CSharpCompilation.Create(
        "GeneratedTest_" + Guid.NewGuid().ToString("N"),
        [CSharpSyntaxTree.ParseText(source, ParseOptions, path: "Implementation.cs")], References,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

    internal static GeneratorDriver Driver(params AdditionalText[] files) => CSharpGeneratorDriver.Create(
        [new ModelGenerator().AsSourceGenerator()], files, ParseOptions,
        driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

    internal static (GeneratorDriver Driver, Compilation Compilation) Run(string yaml, string source = "", string path = "/models/catalogue.app.yaml")
    {
        var driver = Driver(new ModelText(path, yaml));
        driver = driver.RunGeneratorsAndUpdateCompilation(Compilation(source), out var output, out _);
        return (driver, output);
    }

    internal static void Success(GeneratorDriver driver, Compilation compilation)
    {
        Assert.Empty(driver.GetRunResult().Diagnostics);
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning));
    }

    internal static object? Invoke(Compilation compilation, string type, string method, params object?[] args) => InAssembly(compilation, assembly =>
    {
        try { return assembly.GetType(type, throwOnError: true)!.GetMethod(method)!.Invoke(null, args); }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e.InnerException).Throw(); throw; }
    });

    internal static T InAssembly<T>(Compilation compilation, Func<Assembly, T> action)
    {
        using var stream = new MemoryStream();
        var emitted = compilation.Emit(stream);
        Assert.True(emitted.Success, string.Join(Environment.NewLine, emitted.Diagnostics));
        stream.Position = 0;
        var context = new AssemblyLoadContext("generator-test", isCollectible: true);
        try
        {
            var assembly = context.LoadFromStream(stream);
            return action(assembly);
        }
        finally { context.Unload(); }
    }

    internal static ImmutableSortedDictionary<string, string> Sources(GeneratorDriver driver) => driver.GetRunResult()
        .Results.SelectMany(r => r.GeneratedSources).ToImmutableSortedDictionary(s => s.HintName, s => s.SourceText.ToString(), StringComparer.Ordinal);
}
