using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Karu.Tools.Tests;

/// <summary>Exit code and captured output of one tool run.</summary>
public sealed record ToolResult(int ExitCode, string Stdout, string Stderr)
{
    /// <summary>Both streams, for assertions that do not care where a line went.</summary>
    public string Output => Stdout + Stderr;
}

/// <summary>One non-parallel collection: file-based builds of the same tool file must never race.</summary>
[CollectionDefinition("tools", DisableParallelization = true)]
public sealed class ToolsCollection;

/// <summary>Runs <c>dotnet run --file &lt;repo&gt;/tools/&lt;name&gt;.cs -- &lt;args&gt;</c> through DOTNET_HOST_PATH.</summary>
public static class ToolRunner
{
    public static readonly TimeSpan Timeout = TimeSpan.FromMinutes(3);

    /// <summary>The repository root, found from this source file's location.</summary>
    public static string Repository([CallerFilePath] string file = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", ".."));

    public static ToolResult Run(string tool, params string[] args) => RunIn(null, tool, args);

    public static ToolResult RunIn(string? workingDirectory, string tool, params string[] args)
    {
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            WorkingDirectory = workingDirectory ?? Repository(),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var arg in new[] { "run", "--file", Path.Combine(Repository(), "tools", tool + ".cs"), "--" }) start.ArgumentList.Add(arg);
        foreach (var arg in args) start.ArgumentList.Add(arg);
        start.Environment["DOTNET_NOLOGO"] = "1";
        start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(Timeout))
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"Tool '{tool}' did not finish within {Timeout}.");
        }
        return new ToolResult(process.ExitCode, stdout.GetAwaiter().GetResult(), stderr.GetAwaiter().GetResult());
    }
}
