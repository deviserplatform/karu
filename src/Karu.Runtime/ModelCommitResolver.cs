using System.Diagnostics;

namespace Karu.Runtime;

public sealed record ModelCommitResult(string Commit, string? Warning);

/// <summary>Resolves the Git commit of the model folder (spec model-traceability, design §10).</summary>
public static class ModelCommitResolver
{
    public const string EnvironmentVariable = "KARU_MODEL_COMMIT";
    public const string Unknown = "unknown";
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);

    public static ModelCommitResult Resolve(string modelFolder, Func<string, string?> env, TimeSpan? timeout = null)
    {
        var fromEnv = env(EnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(fromEnv)) return new(fromEnv.Trim(), null);

        var deadline = DateTime.UtcNow + (timeout ?? DefaultTimeout);
        try
        {
            if (Git(modelFolder, deadline, "rev-parse", "--show-toplevel") is null)
                return new(Unknown, $"'{modelFolder}' is not inside a Git repository; model commit is unknown.");
            var head = Git(modelFolder, deadline, "rev-parse", "HEAD")?.Trim();
            if (string.IsNullOrEmpty(head))
                return new(Unknown, "Git HEAD could not be resolved; model commit is unknown.");
            var status = Git(modelFolder, deadline, "status", "--porcelain", "--", ".");
            if (status is null)
                return new(Unknown, "git status failed; model commit is unknown.");
            return new(status.Trim().Length > 0 ? head + "-dirty" : head, null);
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or TimeoutException or InvalidOperationException or IOException)
        {
            return new(Unknown, $"Could not run git ({e.Message}); model commit is unknown.");
        }
    }

    /// <summary>Runs git; returns stdout, or null on a non-zero exit. Throws <see cref="TimeoutException"/> past the deadline.</summary>
    private static string? Git(string workingDirectory, DateTime deadline, params string[] args)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var process = Process.Start(psi) ?? throw new InvalidOperationException("git did not start");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        var remaining = deadline - DateTime.UtcNow;
        if (remaining <= TimeSpan.Zero || !process.WaitForExit(remaining))
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            throw new TimeoutException("git timed out");
        }
        process.WaitForExit();
        _ = stderr.Result;
        return process.ExitCode == 0 ? stdout.Result : null;
    }
}
