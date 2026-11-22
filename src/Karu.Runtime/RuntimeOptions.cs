using System.Reflection;
using Karu.Data.Providers;

namespace Karu.Runtime;

/// <summary>
/// Startup options (design §9): <c>--model</c>/KARU_MODEL, <c>--database</c>/KARU_DATABASE, <c>--web-root</c>/KARU_WEB_ROOT,
/// <c>--datasource</c>/KARU_DATASOURCE, <c>--identity</c>/KARU_IDENTITY (text, checked by <c>IdentityStartup.Select</c>). <see cref="DataSource"/> null selects <c>default</c> (see <c>DataSources.Select</c>).
/// Without <c>--web-root</c> or KARU_WEB_ROOT, a release bundle's <c>web/</c> folder beside <c>bin/</c> is the web root (ADR-0029).
/// </summary>
public sealed record RuntimeOptions(string ModelFolder, string? Database = null, string? WebRoot = null, string? DataSource = null, string? Identity = null)
{
    /// <summary>Parses the command line, falling back to environment variables. Other arguments (such as <c>--urls</c>) are left to ASP.NET Core configuration.
    /// When neither names a web root and <paramref name="baseDirectory"/> (the executable's folder) has a sibling <c>web/index.html</c>,
    /// that <c>web</c> folder is the web root.</summary>
    public static RuntimeOptions Parse(IReadOnlyList<string> args, Func<string, string?> env, string? baseDirectory = null)
    {
        string? model = null, database = null, webRoot = null, dataSource = null, identity = null;
        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            var eq = arg.IndexOf('=');
            var name = eq > 0 ? arg[..eq] : arg;
            string? Value()
            {
                if (eq > 0) return arg[(eq + 1)..];
                return i + 1 < args.Count ? args[++i] : null;
            }
            switch (name)
            {
                case "--model": model = Required(name, Value()); break;
                case "--database": database = Required(name, Value()); break;
                case "--web-root": webRoot = Required(name, Value()); break;
                case "--datasource": dataSource = Required(name, Value()); break;
                case "--identity": identity = Required(name, Value()); break;
                default: break; // --urls, --contentRoot and the like belong to ASP.NET Core configuration
            }
        }
        model ??= Nonempty(env("KARU_MODEL"));
        database ??= Nonempty(env("KARU_DATABASE"));
        webRoot ??= Nonempty(env("KARU_WEB_ROOT"));
        webRoot ??= BundledWebRoot(baseDirectory);
        dataSource ??= Nonempty(env(DataSources.SelectionVariable));
        identity ??= Nonempty(env("KARU_IDENTITY"));
        if (model is null) throw new RuntimeStartupException(2, ["No model folder: pass --model <folder> or set KARU_MODEL."]);
        return new RuntimeOptions(model, database, webRoot, dataSource, identity);
    }

    /// <summary>True when the only argument is <c>--version</c>: print <see cref="Version"/> and exit 0 without a model.</summary>
    public static bool IsVersionRequest(IReadOnlyList<string> args) => args is ["--version"];

    /// <summary>The informational version (ADR-0029): the release tag's version, or 0.0.0-dev for local builds.</summary>
    public static string Version =>
        typeof(RuntimeOptions).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0-dev";

    /// <summary>The release bundle layout puts the executables in <c>bin/</c> and the built web app in <c>web/</c>.</summary>
    private static string? BundledWebRoot(string? baseDirectory)
    {
        if (string.IsNullOrEmpty(baseDirectory)) return null;
        var web = Path.GetFullPath(Path.Combine(baseDirectory, "..", "web"));
        return File.Exists(Path.Combine(web, "index.html")) ? web : null;
    }

    private static string Required(string name, string? value) =>
        string.IsNullOrEmpty(value) ? throw new RuntimeStartupException(2, [$"{name} needs a value."]) : value;

    private static string? Nonempty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
}

/// <summary>Startup cannot proceed; <see cref="ExitCode"/> is 2 for option and model errors and 3 for migration status problems.</summary>
public sealed class RuntimeStartupException(int exitCode, IReadOnlyList<string> messages)
    : Exception(string.Join(Environment.NewLine, messages))
{
    public int ExitCode { get; } = exitCode;
    public IReadOnlyList<string> Messages { get; } = messages;
}
