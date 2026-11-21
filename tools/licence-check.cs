#:property PublishAot=false

// Licence check: every NuGet and npm dependency (direct and transitive) must carry an allowed
// SPDX licence or have a named, justified exception. See tools/README.md.
// Exit codes: 0 pass, 1 any failure, 2 usage.

using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

string? rootArg = null, allowArg = null;
for (var i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--help" or "-h" or "-?":
            Console.WriteLine("usage: licence-check [--root <dir>] [--allow <file>]");
            return 0;
        case "--root" when i + 1 < args.Length:
            rootArg = args[++i];
            break;
        case "--allow" when i + 1 < args.Length:
            allowArg = args[++i];
            break;
        default:
            Console.Error.WriteLine($"usage: licence-check [--root <dir>] [--allow <file>] (unexpected argument '{args[i]}')");
            return 2;
    }
}

var root = Path.GetFullPath(rootArg ?? Directory.GetCurrentDirectory());
var allowFile = Path.GetFullPath(allowArg ?? Path.Combine(root, "tools", "licences.allow.txt"));
if (!File.Exists(allowFile))
{
    Console.WriteLine($"licence check failed: allow list '{allowFile}' not found");
    return 1;
}

var allow = AllowList.Parse(File.ReadAllLines(allowFile));
if (allow.Errors.Count > 0)
{
    foreach (var error in allow.Errors) Console.WriteLine($"{allowFile}:{error}");
    Console.WriteLine($"licence check failed: allow list has {allow.Errors.Count} error(s)");
    return 1;
}

var failures = new List<string>();
var used = new HashSet<string>(StringComparer.Ordinal);

void Check(string eco, string name, string version, string licence)
{
    if (allow.Allows(licence)) return;
    var key = allow.Exception(eco, name, licence);
    if (key != null) { used.Add(key); return; }
    failures.Add($"{eco} {name} {version}: licence '{licence}' is not allowed");
}

var nugetCount = CheckNuGet(root, failures, Check);
var npmCount = CheckNpm(root, failures, Check);

foreach (var e in allow.Exceptions)
{
    // An exception counts as used when a checked package of that ecosystem and name reported exactly its licence.
    if (!used.Contains(e.Key) && !Seen.Contains(e.Key))
        Console.WriteLine($"warning: exception for {e.Eco} {e.Name} matched no package");
}

if (failures.Count > 0)
{
    foreach (var line in failures.OrderBy(f => f, StringComparer.Ordinal)) Console.WriteLine(line);
    Console.WriteLine($"licence check failed: {failures.Count} package(s)");
    return 1;
}

Console.WriteLine($"licence check passed: {nugetCount} NuGet and {npmCount} npm packages");
return 0;

static int CheckNuGet(string root, List<string> failures, Action<string, string, string, string> check)
{
    const string hint = "run 'dotnet restore Karu.slnx'";
    var slnx = Path.Combine(root, "Karu.slnx");
    if (!File.Exists(slnx))
    {
        failures.Add($"nuget {slnx}: solution file not found");
        return 0;
    }
    var queue = new Queue<string>();
    foreach (var p in XDocument.Load(slnx).Descendants().Where(e => e.Name.LocalName == "Project"))
    {
        var path = (string?)p.Attribute("Path");
        if (path != null) queue.Enqueue(Path.GetFullPath(Path.Combine(root, path.Replace('\\', '/'))));
    }
    var visited = new HashSet<string>(StringComparer.Ordinal);
    var packages = new Dictionary<string, (string Name, string Version, string Path, string[] Folders)>(StringComparer.OrdinalIgnoreCase);
    while (queue.Count > 0)
    {
        var project = queue.Dequeue();
        if (!visited.Add(project)) continue;
        var dir = Path.GetDirectoryName(project)!;
        var assets = Path.Combine(dir, "obj", "project.assets.json");
        if (!File.Exists(assets))
        {
            failures.Add($"nuget {Path.GetRelativePath(root, project)}: restore output {Path.GetRelativePath(root, assets)} not found; {hint}");
            continue;
        }
        using var doc = JsonDocument.Parse(File.ReadAllText(assets));
        var folders = doc.RootElement.TryGetProperty("packageFolders", out var pf) && pf.ValueKind == JsonValueKind.Object
            ? pf.EnumerateObject().Select(f => f.Name).ToArray() : [];
        if (!doc.RootElement.TryGetProperty("libraries", out var libs) || libs.ValueKind != JsonValueKind.Object) continue;
        foreach (var lib in libs.EnumerateObject())
        {
            var type = lib.Value.TryGetProperty("type", out var t) ? t.GetString() : null;
            var libPath = lib.Value.TryGetProperty("path", out var lp) ? lp.GetString() : null;
            if (type == "project" && libPath != null)
                queue.Enqueue(Path.GetFullPath(Path.Combine(dir, libPath.Replace('\\', '/'))));
            else if (type == "package")
            {
                var slash = lib.Name.LastIndexOf('/');
                var name = slash < 0 ? lib.Name : lib.Name[..slash];
                var version = slash < 0 ? "" : lib.Name[(slash + 1)..];
                packages.TryAdd(lib.Name, (name, version, libPath ?? lib.Name.ToLowerInvariant(), folders));
            }
        }
    }
    foreach (var pkg in packages.Values.OrderBy(p => p.Name, StringComparer.Ordinal).ThenBy(p => p.Version, StringComparer.Ordinal))
    {
        var nuspec = pkg.Folders
            .Select(f => Path.Combine(f, pkg.Path.Replace('\\', '/')))
            .Where(Directory.Exists)
            .SelectMany(d => Directory.GetFiles(d, "*.nuspec"))
            .FirstOrDefault();
        if (nuspec == null)
        {
            failures.Add($"nuget {pkg.Name} {pkg.Version}: .nuspec not found in the package folders; {hint}");
            continue;
        }
        var licence = ReadNuspecLicence(nuspec);
        Seen.Add($"nuget|{pkg.Name}|{licence}");
        check("nuget", pkg.Name, pkg.Version, licence);
    }
    return packages.Count;
}

static string ReadNuspecLicence(string nuspec)
{
    var metadata = XDocument.Load(nuspec).Descendants().FirstOrDefault(e => e.Name.LocalName == "metadata");
    if (metadata == null) return "none";
    var licence = metadata.Elements().FirstOrDefault(e => e.Name.LocalName == "license");
    if (licence != null && !string.IsNullOrWhiteSpace(licence.Value))
        return (string?)licence.Attribute("type") == "file" ? "file:" + licence.Value.Trim() : licence.Value.Trim();
    var url = metadata.Elements().FirstOrDefault(e => e.Name.LocalName == "licenseUrl")?.Value.Trim();
    return string.IsNullOrEmpty(url) ? "none" : "url:" + url;
}

static int CheckNpm(string root, List<string> failures, Action<string, string, string, string> check)
{
    var modules = Path.Combine(root, "web", "node_modules");
    if (!Directory.Exists(modules))
    {
        failures.Add("npm web/node_modules: not found; run 'npm ci' in web/");
        return 0;
    }
    var seen = new HashSet<string>(StringComparer.Ordinal);
    void Walk(string dir)
    {
        foreach (var entry in Directory.GetDirectories(dir).OrderBy(d => d, StringComparer.Ordinal))
        {
            var leaf = Path.GetFileName(entry);
            if (leaf.StartsWith('.')) continue;
            if (leaf.StartsWith('@')) { Walk(entry); continue; }
            var manifest = Path.Combine(entry, "package.json");
            if (!File.Exists(manifest)) continue;
            var (name, version, licence) = ReadPackageJson(manifest, entry, modules);
            if (seen.Add(name + "@" + version))
            {
                Seen.Add($"npm|{name}|{licence}");
                check("npm", name, version, licence);
            }
            if (new DirectoryInfo(entry).LinkTarget != null) continue; // symlinks are checked, not followed
            var nested = Path.Combine(entry, "node_modules");
            if (Directory.Exists(nested)) Walk(nested);
        }
    }
    Walk(modules);
    return seen.Count;
}

static (string Name, string Version, string Licence) ReadPackageJson(string manifest, string dir, string modules)
{
    string name = Path.GetFileName(dir), version = "unknown", licence = "none";
    var parent = Path.GetFileName(Path.GetDirectoryName(dir));
    if (parent != null && parent.StartsWith('@')) name = parent + "/" + name;
    try
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(manifest), new JsonDocumentOptions { AllowTrailingCommas = true });
        var r = doc.RootElement;
        if (r.ValueKind != JsonValueKind.Object) return (name, version, licence);
        if (r.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String && n.GetString() is { Length: > 0 } ns) name = ns;
        if (r.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } vs) version = vs;
        if (r.TryGetProperty("license", out var l))
        {
            if (l.ValueKind == JsonValueKind.String) licence = l.GetString()!.Trim();
            else if (l.ValueKind == JsonValueKind.Object && l.TryGetProperty("type", out var lt) && lt.ValueKind == JsonValueKind.String)
                licence = lt.GetString()!.Trim();
        }
        else if (r.TryGetProperty("licenses", out var ls) && ls.ValueKind == JsonValueKind.Array)
        {
            var types = ls.EnumerateArray()
                .Select(x => x.ValueKind == JsonValueKind.Object && x.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString()!.Trim() : "")
                .Where(t => t.Length > 0).ToArray();
            if (types.Length > 0) licence = string.Join(" AND ", types);
        }
        if (licence.Length == 0) licence = "none";
    }
    catch (JsonException) { }
    return (name, version, licence);
}

static class Seen
{
    static readonly HashSet<string> keys = new(StringComparer.Ordinal);
    public static void Add(string key) => keys.Add(key);
    public static bool Contains(string exceptionKey) => keys.Contains(exceptionKey);
}

sealed record AllowException(string Eco, string Name, string Licence, string Reason)
{
    public string Key => $"{Eco}|{Name}|{Licence}";
}

sealed class AllowList
{
    static readonly Regex Id = new(@"^[A-Za-z0-9.+-]+( WITH [A-Za-z0-9.+-]+)?$", RegexOptions.CultureInvariant);
    readonly HashSet<string> ids = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, AllowException> exceptions = new(StringComparer.Ordinal);
    public List<string> Errors { get; } = [];
    public IEnumerable<AllowException> Exceptions => exceptions.Values;

    public static AllowList Parse(string[] lines)
    {
        var list = new AllowList();
        for (var i = 0; i < lines.Length; i++)
        {
            var n = i + 1;
            var line = lines[i].Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            if (line.StartsWith("exception:", StringComparison.Ordinal))
            {
                var parts = line["exception:".Length..].Split('|', 4).Select(p => p.Trim()).ToArray();
                if (parts.Length != 4) { list.Errors.Add($"{n}: malformed exception line, expected 'exception: <nuget|npm> | <package> | <licence> | <reason>'"); continue; }
                if (parts[0] != "nuget" && parts[0] != "npm") { list.Errors.Add($"{n}: unknown ecosystem '{parts[0]}', expected nuget or npm"); continue; }
                if (parts[1].Length == 0) { list.Errors.Add($"{n}: exception has no package name"); continue; }
                if (parts[2].Length == 0) { list.Errors.Add($"{n}: exception has no licence"); continue; }
                if (parts[3].Length == 0) { list.Errors.Add($"{n}: exception for {parts[0]} {parts[1]} has no reason"); continue; }
                var e = new AllowException(parts[0], parts[1], parts[2], parts[3]);
                list.exceptions[e.Key] = e;
            }
            else
            {
                var id = Regex.Replace(line, @"\s+", " ");
                if (!Id.IsMatch(id)) { list.Errors.Add($"{n}: malformed line '{line}', expected an SPDX id or an exception line"); continue; }
                list.ids.Add(id);
            }
        }
        return list;
    }

    public string? Exception(string eco, string name, string licence)
    {
        var key = $"{eco}|{name}|{licence}";
        return exceptions.ContainsKey(key) ? key : null;
    }

    public bool Allows(string licence)
    {
        var lower = licence.Trim();
        if (lower.Length == 0 || lower.Equals("none", StringComparison.OrdinalIgnoreCase)
            || lower.StartsWith("url:", StringComparison.OrdinalIgnoreCase) || lower.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
            || lower.Equals("UNLICENSED", StringComparison.OrdinalIgnoreCase)
            || lower.StartsWith("SEE LICENSE IN", StringComparison.OrdinalIgnoreCase)) return false;
        var tokens = Tokenise(lower);
        var pos = 0;
        try
        {
            var result = ParseOr(tokens, ref pos);
            return pos == tokens.Count && result;
        }
        catch (FormatException) { return false; }
    }

    static List<string> Tokenise(string text)
    {
        var tokens = new List<string>();
        var sb = new StringBuilder();
        void Flush() { if (sb.Length > 0) { tokens.Add(sb.ToString()); sb.Clear(); } }
        foreach (var c in text)
        {
            if (c == '(' || c == ')') { Flush(); tokens.Add(c.ToString()); }
            else if (char.IsWhiteSpace(c)) Flush();
            else sb.Append(c);
        }
        Flush();
        return tokens;
    }

    static bool IsOp(string t) => t.Equals("AND", StringComparison.OrdinalIgnoreCase) || t.Equals("OR", StringComparison.OrdinalIgnoreCase)
        || t.Equals("WITH", StringComparison.OrdinalIgnoreCase) || t == "(" || t == ")";

    // Both sides are always parsed (no short-circuit) so a syntax error anywhere makes the whole expression unparsable.
    bool ParseOr(List<string> t, ref int p)
    {
        var result = ParseAnd(t, ref p);
        while (p < t.Count && t[p].Equals("OR", StringComparison.OrdinalIgnoreCase)) { p++; var rhs = ParseAnd(t, ref p); result |= rhs; }
        return result;
    }

    bool ParseAnd(List<string> t, ref int p)
    {
        var result = ParseTerm(t, ref p);
        while (p < t.Count && t[p].Equals("AND", StringComparison.OrdinalIgnoreCase)) { p++; var rhs = ParseTerm(t, ref p); result &= rhs; }
        return result;
    }

    bool ParseTerm(List<string> t, ref int p)
    {
        if (p >= t.Count) throw new FormatException("unexpected end");
        if (t[p] == "(")
        {
            p++;
            var inner = ParseOr(t, ref p);
            if (p >= t.Count || t[p] != ")") throw new FormatException("missing )");
            p++;
            return inner;
        }
        if (IsOp(t[p])) throw new FormatException("unexpected " + t[p]);
        var id = t[p++];
        if (p < t.Count && t[p].Equals("WITH", StringComparison.OrdinalIgnoreCase))
        {
            p++;
            if (p >= t.Count || IsOp(t[p])) throw new FormatException("WITH needs an exception id");
            id += " WITH " + t[p++];
        }
        return ids.Contains(id);
    }
}
