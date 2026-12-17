#:property PublishAot=false

// Release smoke test (ADR-0029, ADR-0040). Three modes, all run by .github/workflows/release.yml before anything is
// published:
//   bundle <bundle-dir> <model-dir> [--version <v>]
//     Checks the bundle layout, runs bin/karu --version, validate, migrations check and migrate (into a temporary
//     SQLite file) on the model, then starts bin/karu-runtime without --web-root and fetches /, /theme.css and
//     /api/session. The model's extension projects must already be built. The bundle folder name ends in the RID
//     (karu-<version>-<rid>): win-* bundles must hold Microsoft.Data.SqlClient.SNI.LICENSE.txt, the others must not.
//   packages <feed-dir> <model-dir> --version <v>
//     Checks that the feed holds the six extension SDK packages at <v>, copies the model to a temporary folder,
//     rewrites its extension projects from source references to package references and runs dotnet build and
//     dotnet test on them against the feed only (other packages come from nuget.org).
//   tool <feed-dir> <model-dir> --version <v>
//     Checks that the feed holds the CLI tool package Karu.Cli at <v>, installs it from the feed only into a temporary
//     tool path and runs the same CLI checks as the bundle mode. The model's extension projects must already be built.
// Exit codes: 0 pass, 1 any failure, 2 usage. See tools/README.md.

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Xml.Linq;

const string Usage = "usage: release-smoke bundle <bundle-dir> <model-dir> [--version <v>]\n" +
                     "       release-smoke packages <feed-dir> <model-dir> --version <v>\n" +
                     "       release-smoke tool <feed-dir> <model-dir> --version <v>";
string[] Packages = ["Karu.Extensions.Sdk", "Karu.Extensions.Generator", "Karu.Extensions.Testing", "Karu.Model", "Karu.Extensions", "Karu.Metamodel"];

if (args is ["--help" or "-h" or "-?"]) { Console.WriteLine(Usage); return 0; }
if (args.Length < 3 || args[0] is not ("bundle" or "packages" or "tool")) return UsageError(null);
string mode = args[0], target = Path.GetFullPath(args[1]), model = Path.GetFullPath(args[2]);
string? version = null;
for (var i = 3; i < args.Length; i++)
{
    if (args[i] == "--version" && i + 1 < args.Length) version = args[++i];
    else return UsageError($"unexpected argument '{args[i]}'");
}
if (mode is "packages" or "tool" && version is null) return UsageError($"{mode} needs --version <v>");
if (!File.Exists(Path.Combine(model, "app.yaml"))) return Fail($"model folder '{model}' has no app.yaml");

var scratch = Path.Combine(Path.GetTempPath(), "karu-release-smoke-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(scratch);
try
{
    return mode switch { "bundle" => Bundle(), "packages" => PackagesMode(), _ => ToolMode() };
}
finally
{
    try { Directory.Delete(scratch, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
}

int Bundle()
{
    var exe = OperatingSystem.IsWindows() ? ".exe" : "";
    var karu = Path.Combine(target, "bin", "karu" + exe);
    var runtime = Path.Combine(target, "bin", "karu-runtime" + exe);
    var missing = new[] { karu, runtime, Path.Combine(target, "web", "index.html"), Path.Combine(target, "schemas", "manifest.schema.json"),
            Path.Combine(target, "LICENSE"), Path.Combine(target, "README.txt") }
        .Where(f => !File.Exists(f)).ToList();

    // add-sqlserver-provider D3: the Windows bundles hold the SNI licence terms and no other bundle does. The RID is
    // the end of the bundle folder name (karu-<version>-<rid>).
    var sniLicence = Path.Combine(target, "Microsoft.Data.SqlClient.SNI.LICENSE.txt");
    var windows = Regex.IsMatch(Path.GetFileName(target), @"-win-[a-z0-9]+$");
    var unexpected = !windows && File.Exists(sniLicence);
    if (windows && !File.Exists(sniLicence)) missing.Add(sniLicence);
    if (missing.Count > 0 || unexpected)
    {
        foreach (var f in missing) Console.WriteLine($"missing {Path.GetRelativePath(target, f)}");
        if (unexpected) Console.WriteLine($"unexpected {Path.GetRelativePath(target, sniLicence)}");
        return Fail($"bundle '{target}' is incomplete");
    }

    var database = Path.Combine(scratch, "smoke.db");
    if ((VersionCheck(karu, "karu", null) ?? VersionCheck(runtime, "karu-runtime", null) ?? CliCommands(karu, database, null)) is { } failed)
        return failed;

    var port = FreePort();
    var start = Start(runtime, ["--model", model, "--database", database, "--urls", $"http://127.0.0.1:{port}"], new()
    {
        ["ASPNETCORE_ENVIRONMENT"] = "Development",
        ["KARU_MODEL_COMMIT"] = "release-smoke",
    });
    using var process = start.Process;
    try
    {
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}"), Timeout = TimeSpan.FromSeconds(10) };
        var deadline = DateTime.UtcNow.AddSeconds(90);
        HttpResponseMessage? session = null;
        while (DateTime.UtcNow < deadline && !process.HasExited)
        {
            try { session = http.GetAsync("/api/session").GetAwaiter().GetResult(); break; }
            catch (HttpRequestException) { Thread.Sleep(500); }
            catch (TaskCanceledException) { Thread.Sleep(500); }
        }
        if (session is null)
            return Fail($"karu-runtime did not answer within 90 s{(process.HasExited ? $" (exited {process.ExitCode})" : "")}\n{start.Output()}");

        var checks = new (string Path, Func<HttpResponseMessage, string, bool> Ok, string Expected)[]
        {
            ("/api/session", (r, body) => r.StatusCode == HttpStatusCode.OK && body.Contains("\"devUsers\"", StringComparison.Ordinal), "200 with devUsers"),
            ("/", (r, body) => r.StatusCode == HttpStatusCode.OK && body.Contains("<!doctype html", StringComparison.OrdinalIgnoreCase), "200 index.html from the bundled web/"),
            ("/theme.css", (r, _) => r.StatusCode == HttpStatusCode.OK && r.Content.Headers.ContentType?.MediaType == "text/css", "200 text/css"),
        };
        foreach (var check in checks)
        {
            using var response = http.GetAsync(check.Path).GetAwaiter().GetResult();
            var body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (!check.Ok(response, body))
                return Fail($"GET {check.Path} answered {(int)response.StatusCode}, expected {check.Expected}\n{start.Output()}");
            Console.WriteLine($"ok GET {check.Path}");
        }
    }
    finally
    {
        if (!process.HasExited) process.Kill(entireProcessTree: true);
        process.WaitForExit();
    }
    Console.WriteLine("release smoke passed: bundle");
    return 0;
}

// The CLI checks the bundle and tool modes share. Each returns null when it passed, or the exit code of its failure.
int? VersionCheck(string file, string name, Dictionary<string, string>? env)
{
    var v = Exec(file, ["--version"], env);
    if (v.Code != 0) return Fail($"{name} --version exited {v.Code}\n{v.Output}");
    var printed = v.Stdout.Trim();
    if (version is not null && !printed.StartsWith(version, StringComparison.Ordinal) || !Regex.IsMatch(printed, @"^\d+\.\d+\.\d+"))
        return Fail($"{name} --version printed '{printed}', expected {version ?? "a version"}");
    Console.WriteLine($"ok {name} --version: {printed}");
    return null;
}

int? CliCommands(string karu, string database, Dictionary<string, string>? env)
{
    foreach (var command in new[] { new[] { "validate", model }, ["migrations", "check", model], ["migrate", model, "--database", database] })
    {
        var r = Exec(karu, command, env);
        if (r.Code != 0) return Fail($"karu {string.Join(' ', command)} exited {r.Code}\n{r.Output}");
        Console.WriteLine($"ok karu {command[0]}{(command[0] == "migrations" ? " check" : "")}");
    }
    return null;
}

int ToolMode()
{
    var package = $"Karu.Cli.{version}.nupkg";
    if (!File.Exists(Path.Combine(target, package)))
    {
        Console.WriteLine($"missing {package}");
        return Fail($"feed '{target}' is incomplete");
    }

    // The feed is the only source, so the tool installed is the package just built, never a copy from nuget.org.
    var config = Path.Combine(scratch, "NuGet.Config");
    new XDocument(new XElement("configuration",
        new XElement("packageSources", new XElement("clear"),
            new XElement("add", new XAttribute("key", "karu"), new XAttribute("value", target)))))
        .Save(config);
    var toolPath = Path.Combine(scratch, "tool");
    var dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet";
    var install = Exec(dotnet, ["tool", "install", "Karu.Cli", "--version", version!, "--tool-path", toolPath, "--configfile", config], new()
    {
        ["NUGET_PACKAGES"] = Path.Combine(scratch, "packages"),
        ["NUGET_HTTP_CACHE_PATH"] = Path.Combine(scratch, "http-cache"),
    }, TimeSpan.FromMinutes(5));
    if (install.Code != 0) return Fail($"dotnet tool install Karu.Cli {version} exited {install.Code}\n{install.Output}");
    Console.WriteLine($"ok dotnet tool install Karu.Cli {version}");

    // A framework-dependent tool finds the runtime through DOTNET_ROOT. dotnet tool install leaves it to the user's
    // setup, so point it at the dotnet that installed the tool when nothing else does.
    var env = new Dictionary<string, string>();
    if (Environment.GetEnvironmentVariable("DOTNET_ROOT") is null && Path.IsPathRooted(dotnet))
        env["DOTNET_ROOT"] = Path.GetDirectoryName(dotnet)!;
    var karu = Path.Combine(toolPath, "karu" + (OperatingSystem.IsWindows() ? ".exe" : ""));
    if ((VersionCheck(karu, "karu", env) ?? CliCommands(karu, Path.Combine(scratch, "smoke.db"), env)) is { } failed)
        return failed;
    Console.WriteLine($"release smoke passed: tool {version}");
    return 0;
}

int PackagesMode()
{
    var missing = Packages.Where(p => !File.Exists(Path.Combine(target, $"{p}.{version}.nupkg"))).ToList();
    if (missing.Count > 0)
    {
        foreach (var p in missing) Console.WriteLine($"missing {p}.{version}.nupkg");
        return Fail($"feed '{target}' is incomplete");
    }

    // The extension tests find their model by walking up to Karu.slnx, so the copy keeps the samples/<name> shape
    // under a marker file. Nothing else reads the marker.
    var root = Path.Combine(scratch, "app");
    var copy = Path.Combine(root, "samples", Path.GetFileName(model));
    CopyDirectory(model, copy);
    File.WriteAllText(Path.Combine(root, "Karu.slnx"), "<Solution />\n");

    // What an application repository holds next to its model: the build defaults Karu's own Directory.Build.props
    // gives the sample, and a NuGet.Config that takes Karu packages from the feed only.
    File.WriteAllText(Path.Combine(root, "Directory.Build.props"), """
        <Project>
          <PropertyGroup>
            <TargetFramework>net10.0</TargetFramework>
            <Nullable>enable</Nullable>
            <ImplicitUsings>enable</ImplicitUsings>
            <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
          </PropertyGroup>
        </Project>
        """);
    new XDocument(new XElement("configuration",
        new XElement("packageSources", new XElement("clear"),
            new XElement("add", new XAttribute("key", "karu"), new XAttribute("value", target)),
            new XElement("add", new XAttribute("key", "nuget.org"), new XAttribute("value", "https://api.nuget.org/v3/index.json"))),
        new XElement("packageSourceMapping",
            new XElement("packageSource", new XAttribute("key", "karu"), new XElement("package", new XAttribute("pattern", "Karu.*"))),
            new XElement("packageSource", new XAttribute("key", "nuget.org"), new XElement("package", new XAttribute("pattern", "*"))))))
        .Save(Path.Combine(root, "NuGet.Config"));

    var projects = Directory.GetFiles(Path.Combine(copy, "extensions"), "*.csproj", SearchOption.AllDirectories)
        .OrderBy(p => Path.GetFileNameWithoutExtension(p).EndsWith(".Tests", StringComparison.Ordinal)).ThenBy(p => p, StringComparer.Ordinal).ToList();
    if (projects.Count == 0) return Fail($"model '{model}' has no extension projects");
    foreach (var project in projects)
    {
        var problem = UsePackages(project, version!);
        if (problem is not null) return Fail(problem);
    }

    var env = new Dictionary<string, string>
    {
        ["NUGET_PACKAGES"] = Path.Combine(scratch, "packages"),
        ["NUGET_HTTP_CACHE_PATH"] = Path.Combine(scratch, "http-cache"),
        ["MSBUILDDISABLENODEREUSE"] = "1",
    };
    var dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet";
    foreach (var project in projects)
    {
        var isTest = Path.GetFileNameWithoutExtension(project).EndsWith(".Tests", StringComparison.Ordinal);
        string[] command = [isTest ? "test" : "build", project, "-p:UseSharedCompilation=false", "-nologo"];
        var r = Exec(dotnet, command, env, TimeSpan.FromMinutes(8));
        if (r.Code != 0) return Fail($"dotnet {command[0]} {Path.GetRelativePath(root, project)} exited {r.Code}\n{r.Output}");
        Console.WriteLine($"ok dotnet {command[0]} {Path.GetFileName(project)}");
    }
    Console.WriteLine($"release smoke passed: packages {version}");
    return 0;
}

// Replaces each ProjectReference into Karu's src/ with a PackageReference at the release version. The generator is
// an analyzer, so it stays private to the extension project.
static string? UsePackages(string project, string version)
{
    var document = XDocument.Load(project);
    var replaced = 0;
    foreach (var reference in document.Descendants("ProjectReference").ToList())
    {
        var include = reference.Attribute("Include")?.Value.Replace('\\', '/') ?? "";
        var match = Regex.Match(include, @"(^|/)src/(Karu\.[A-Za-z.]+)/\2\.csproj$");
        if (!match.Success) continue;
        var name = match.Groups[2].Value;
        var package = new XElement("PackageReference", new XAttribute("Include", name), new XAttribute("Version", version));
        if (name == "Karu.Extensions.Generator") package.Add(new XAttribute("PrivateAssets", "all"));
        reference.ReplaceWith(package);
        replaced++;
    }
    if (replaced == 0) return $"{Path.GetFileName(project)} has no Karu source reference to replace";
    document.Save(project);
    return null;
}

static void CopyDirectory(string from, string to)
{
    Directory.CreateDirectory(to);
    foreach (var file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
    foreach (var directory in Directory.GetDirectories(from))
    {
        var name = Path.GetFileName(directory);
        if (name is "bin" or "obj" or "data" or "TestResults" or ".git") continue;
        CopyDirectory(directory, Path.Combine(to, name));
    }
}

static int FreePort()
{
    var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    var port = ((IPEndPoint)listener.LocalEndpoint).Port;
    listener.Stop();
    return port;
}

static ProcessStartInfo Info(string file, IEnumerable<string> arguments, Dictionary<string, string>? env)
{
    var start = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
    foreach (var a in arguments) start.ArgumentList.Add(a);
    // Inherited Karu settings would change what is tested (the bundled web root above all).
    foreach (var name in new[] { "KARU_MODEL", "KARU_DATABASE", "KARU_WEB_ROOT", "KARU_DATASOURCE", "KARU_IDENTITY" }) start.Environment.Remove(name);
    start.Environment["DOTNET_NOLOGO"] = "1";
    start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
    foreach (var (k, v) in env ?? []) start.Environment[k] = v;
    return start;
}

static (int Code, string Stdout, string Output) Exec(string file, string[] arguments, Dictionary<string, string>? env, TimeSpan? timeout = null)
{
    using var process = Process.Start(Info(file, arguments, env))!;
    var stdout = process.StandardOutput.ReadToEndAsync();
    var stderr = process.StandardError.ReadToEndAsync();
    if (!process.WaitForExit(timeout ?? TimeSpan.FromMinutes(3)))
    {
        process.Kill(entireProcessTree: true);
        process.WaitForExit();
        return (-1, stdout.Result, $"timed out\n{stdout.Result}{stderr.Result}");
    }
    return (process.ExitCode, stdout.Result, stdout.Result + stderr.Result);
}

static (Process Process, Func<string> Output) Start(string file, string[] arguments, Dictionary<string, string> env)
{
    var output = new System.Text.StringBuilder();
    var process = new Process { StartInfo = Info(file, arguments, env) };
    process.OutputDataReceived += (_, e) => { if (e.Data is not null) lock (output) output.AppendLine(e.Data); };
    process.ErrorDataReceived += (_, e) => { if (e.Data is not null) lock (output) output.AppendLine(e.Data); };
    process.Start();
    process.BeginOutputReadLine();
    process.BeginErrorReadLine();
    return (process, () => { lock (output) return output.ToString(); });
}

static int Fail(string message)
{
    Console.WriteLine($"release smoke failed: {message}");
    return 1;
}

int UsageError(string? message)
{
    Console.Error.WriteLine(message is null ? Usage : $"{Usage}\n({message})");
    return 2;
}
