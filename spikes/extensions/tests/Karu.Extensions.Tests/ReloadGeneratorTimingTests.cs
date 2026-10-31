using System.Diagnostics;
using Karu.Runtime;
using Xunit;
using Xunit.Abstractions;

namespace Karu.Extensions.Tests;

/// <summary>Question 8: collectible ALC unload + reload after a rebuild of the same DLL path.</summary>
public sealed class HotReloadTests(ITestOutputHelper output)
{
    static string Version(decimal factor) => LoadFailureTests.Usings + $$"""
        [KaruContract("HasAtLeastOneLine")] public sealed class R : Rule { public override RuleResult Check(Record o) => RuleResult.Ok; }
        [KaruContract("OrderTotal")] public sealed class C : Calculation<decimal>
        {
            public override decimal Calculate(Record o) => {{factor}}m * o.Children("lines").Sum(l => l.Get<int>("quantity") * l.Get<decimal>("unitPrice"));
        }
        """;

    [Fact]
    public void Rebuilt_assembly_at_the_same_path_reloads_and_the_old_one_is_collected()
    {
        var dir = Path.Combine(Path.GetTempPath(), "karu-reload-" + Guid.NewGuid().ToString("N"));
        var dll = Spike.Compile("Reloadable", Version(1), dir);

        var (v1, weak1) = Spike.LoadInvokeUnload(dll, Spike.OrderWithTwoLines);
        Assert.Equal(Spike.OrderWithTwoLinesTotal, v1);

        // "Rebuild": overwrite the DLL in place. Works because the loader reads bytes and never locks the file.
        Spike.Compile("Reloadable", Version(2), dir);
        var sw = Stopwatch.StartNew();
        var (v2, weak2) = Spike.LoadInvokeUnload(dll, Spike.OrderWithTwoLines);
        output.WriteLine($"reload (load+validate+1 call+unload) took {sw.Elapsed.TotalMilliseconds:F1} ms");
        Assert.Equal(2 * Spike.OrderWithTwoLinesTotal, v2);

        Assert.True(Spike.WaitForCollection(weak1), "v1 load context was not collected");
        Assert.True(Spike.WaitForCollection(weak2), "v2 load context was not collected");
    }

    [Theory]
    [InlineData("Orders.Untyped")]
    [InlineData("Orders.Typed")]
    public void Real_extension_assemblies_unload(string project)
    {
        var (total, weak) = Spike.LoadInvokeUnload(Spike.ExtensionDll(project), Spike.OrderWithTwoLines);
        Assert.Equal(Spike.OrderWithTwoLinesTotal, total);
        Assert.True(Spike.WaitForCollection(weak), $"{project} load context was not collected");
    }
}

/// <summary>Question 2/3: generated types exist in the compiled assembly and nowhere on disk.</summary>
public sealed class GeneratorTests
{
    [Fact]
    public void Typed_assembly_contains_generated_types_compiled_from_yaml()
    {
        var set = ExtensionLoader.Load(Spike.Model, Spike.ExtensionDll("Orders.Typed"));
        try
        {
            var typed = set.Get("OrderTotal").GetType().Assembly;
            var names = typed.GetTypes().Select(t => t.FullName).ToHashSet();
            Assert.Contains("Karu.Model.Orders.Order", names);
            Assert.Contains("Karu.Model.Orders.OrderLine", names);
            Assert.Contains("Karu.Model.Orders.OrderTotalCalculation", names);
            Assert.Contains("Karu.Model.Orders.HasAtLeastOneLineRule", names);
            Assert.Equal("Order", set.Get("OrderTotal").InputEntity);
        }
        finally { set.Unload(); }
    }

    [Fact]
    public void No_generated_source_file_exists_anywhere_in_the_spike()
    {
        var generated = Directory.EnumerateFiles(Spike.Root, "*.g.cs", SearchOption.AllDirectories)
            .Where(p => p.Contains("Model", StringComparison.Ordinal))
            .ToList();
        Assert.Empty(generated);
    }
}

/// <summary>Question 7: rough cost. Numbers go to the test output (run with console verbosity=detailed).</summary>
public sealed class TimingTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("Orders.Untyped")]
    [InlineData("Orders.Typed")]
    public async Task In_process_10000_vs_out_of_process_1000(string project)
    {
        var input = Spike.Json(Spike.OrderWithTwoLines);
        var set = ExtensionLoader.Load(Spike.Model, Spike.ExtensionDll(project));
        var inproc = new InProcessInvoker(Spike.Model, set);
        for (var i = 0; i < 1000; i++) await inproc.InvokeAsync("OrderTotal", input); // warm-up

        var sw = Stopwatch.StartNew();
        for (var i = 0; i < 10_000; i++) await inproc.InvokeAsync("OrderTotal", input);
        var inprocMs = sw.Elapsed.TotalMilliseconds;
        set.Unload();

        sw.Restart();
        await using var oop = await OutOfProcessInvoker.StartAsync(Spike.HostDll, Spike.ModelRoot, Spike.ExtensionDll(project));
        var startMs = sw.Elapsed.TotalMilliseconds;
        for (var i = 0; i < 100; i++) await oop.InvokeAsync("OrderTotal", input); // warm-up
        sw.Restart();
        for (var i = 0; i < 1_000; i++) await oop.InvokeAsync("OrderTotal", input);
        var oopMs = sw.Elapsed.TotalMilliseconds;

        var line = $"TIMING {project}: in-process 10,000 calls = {inprocMs:F1} ms ({inprocMs * 1000 / 10_000:F2} us/call); " +
                   $"out-of-process 1,000 calls = {oopMs:F1} ms ({oopMs * 1000 / 1_000:F1} us/call); host start = {startMs:F0} ms; " +
                   $"ratio per call = {(oopMs / 1_000) / (inprocMs / 10_000):F0}x";
        output.WriteLine(line);
        File.AppendAllText(Path.Combine(AppContext.BaseDirectory, "timings.txt"), DateTime.Now.ToString("s") + " " + line + Environment.NewLine);
        Assert.True(inprocMs > 0 && oopMs > 0);
    }
}
