#:property PublishAot=false

// Agent trailer check: every commit in <base>..<head> authored by an email on the agent author list
// must carry a non-empty Requested-by: trailer. See tools/README.md.
// Exit codes: 0 pass, 1 any failure, 2 usage.

using System.Diagnostics;

string? baseRev = null, headRev = null, authorsArg = null;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--help" or "-h" or "-?":
            Console.WriteLine("usage: agent-trailer-check <base> <head> [--authors <file>]");
            return 0;
        case "--authors" when i + 1 < args.Length:
            authorsArg = args[++i];
            break;
        default:
            if (args[i].StartsWith("--", StringComparison.Ordinal) || (baseRev is not null && headRev is not null))
            {
                Console.Error.WriteLine($"usage: agent-trailer-check <base> <head> [--authors <file>] (unexpected argument '{args[i]}')");
                return 2;
            }
            if (baseRev is null) baseRev = args[i]; else headRev = args[i];
            break;
    }
}
if (baseRev is null || headRev is null)
{
    Console.Error.WriteLine("usage: agent-trailer-check <base> <head> [--authors <file>]");
    return 2;
}

var authorsFile = Path.GetFullPath(authorsArg ?? Path.Combine(".github", "agent-authors.txt"));
if (!File.Exists(authorsFile))
{
    Console.WriteLine($"agent trailer check failed: author list '{authorsFile}' not found");
    return 1;
}
var agents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
foreach (var raw in File.ReadAllLines(authorsFile))
{
    var line = raw.Trim();
    if (line.Length == 0 || line.StartsWith('#')) continue;
    agents.Add(line);
}

foreach (var rev in new[] { baseRev, headRev })
{
    var (code, _, err) = Git("rev-parse", "--verify", rev + "^{commit}");
    if (code != 0)
    {
        Console.WriteLine($"cannot resolve revision '{rev}'");
        if (err.Length > 0) Console.WriteLine(err);
        return 1;
    }
}

var log = Git("log", "--format=%H%x1f%ae%x1f%s%x1f%(trailers:key=Requested-by,valueonly,separator=%x1d)%x1e", $"{baseRev}..{headRev}");
if (log.Code != 0)
{
    Console.WriteLine($"git log failed with exit code {log.Code}");
    if (log.Err.Length > 0) Console.WriteLine(log.Err);
    return 1;
}

int checkedCount = 0, byAgents = 0, failed = 0;
foreach (var record in log.Out.Split('\u001e'))
{
    var text = record.Trim('\n', '\r');
    if (text.Length == 0) continue;
    var fields = text.Split('\u001f');
    if (fields.Length < 4) continue;
    checkedCount++;
    var sha = fields[0];
    var email = fields[1].Trim();
    var subject = fields[2];
    if (!agents.Contains(email)) continue;
    byAgents++;
    var hasTrailer = fields[3].Split('\u001d').Any(value => value.Trim().Length > 0);
    if (hasTrailer) continue;
    failed++;
    Console.WriteLine($"{sha} {email} \"{subject}\": agent commit without a Requested-by: trailer");
}

if (failed > 0)
{
    Console.WriteLine($"agent trailer check failed: {failed} commit(s)");
    return 1;
}
Console.WriteLine($"checked {checkedCount} commit(s), {byAgents} by agents");
return 0;

static (int Code, string Out, string Err) Git(params string[] gitArgs)
{
    var start = new ProcessStartInfo("git")
    {
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
    };
    foreach (var arg in gitArgs) start.ArgumentList.Add(arg);
    using var process = Process.Start(start)!;
    var stdout = process.StandardOutput.ReadToEndAsync();
    var stderr = process.StandardError.ReadToEndAsync();
    process.WaitForExit();
    return (process.ExitCode, stdout.GetAwaiter().GetResult(), stderr.GetAwaiter().GetResult().Trim());
}
