using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Karu.Runtime;

/// <summary>Wire messages of the stdin/stdout protocol: one JSON object per line.</summary>
public sealed record HostRequest(int Id, string Contract, JsonElement Input);
public sealed record HostResponse(int Id, InvocationResult? Result, string? Error);
public sealed record HostReady(bool Ready, IReadOnlyList<string> Contracts, IReadOnlyList<string> Errors);

/// <summary>
/// Minimal out-of-process invoker (ADR-0005 exit path): starts Karu.ExtensionHost as a child process and
/// exchanges line-delimited JSON over stdin/stdout. Same interface, same contracts, same extension DLLs.
/// </summary>
public sealed class OutOfProcessInvoker : IExtensionInvoker, IAsyncDisposable
{
    readonly Process _process;
    readonly SemaphoreSlim _gate = new(1, 1);
    int _nextId;

    OutOfProcessInvoker(Process process) => _process = process;

    public static async Task<OutOfProcessInvoker> StartAsync(string hostDll, string modelRoot, string extensionDll, CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo("dotnet")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = false,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add(hostDll);
        psi.ArgumentList.Add(modelRoot);
        psi.ArgumentList.Add(extensionDll);
        var process = Process.Start(psi) ?? throw new InvalidOperationException("Could not start extension host.");
        var line = await process.StandardOutput.ReadLineAsync(ct) ?? throw new InvalidOperationException("Extension host exited before it was ready.");
        var ready = JsonSerializer.Deserialize<HostReady>(line, Json.Options)!;
        if (!ready.Ready)
        {
            await process.WaitForExitAsync(ct);
            throw new ExtensionLoadException(ready.Errors);
        }
        return new OutOfProcessInvoker(process);
    }

    public async Task<InvocationResult> InvokeAsync(string contract, JsonElement input, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            var id = ++_nextId;
            await _process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(new HostRequest(id, contract, input), Json.Options).AsMemory(), ct);
            await _process.StandardInput.FlushAsync(ct);
            var line = await _process.StandardOutput.ReadLineAsync(ct) ?? throw new InvalidOperationException("Extension host closed its output.");
            var response = JsonSerializer.Deserialize<HostResponse>(line, Json.Options)!;
            if (response.Id != id) throw new InvalidOperationException($"Out-of-order response {response.Id} for {id}.");
            return response.Result ?? throw new ExtensionInvocationException(contract, response.Error ?? "unknown error (out of process)");
        }
        finally { _gate.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        _process.StandardInput.Close(); // host exits on EOF
        if (!_process.WaitForExit(5000)) _process.Kill();
        await Task.CompletedTask;
        _process.Dispose();
    }
}
