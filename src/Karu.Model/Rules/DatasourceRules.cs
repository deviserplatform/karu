using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

/// <summary>Data source checks the schema leaves open: the dialect, the keys each dialect takes, and the required
/// default entry. The schema keeps a plain dialect string because oneOf branch scoring cannot tell
/// "wrong dialect" from "keys of the other dialect" in a readable way.</summary>
static class DatasourceRules
{
    /// <summary>The supported dialects with the one key each takes and an example of it.</summary>
    static readonly (string Dialect, string Key, string Example)[] Shapes =
    [
        ("sqlite", "file", "file: data/app.db"),
        ("postgresql", "connectionEnv", "connectionEnv: KARU_POSTGRES_CONNECTION"),
    ];

    static readonly string[] AllowedKeys = ["dialect", "file", "connectionEnv"];

    public static string SupportedList => string.Join(", ", Shapes.Select(s => s.Dialect));

    /// <summary>The dialect names declared by well-formed entries, in declaration order (unknown names included).</summary>
    public static IReadOnlyList<string> DeclaredDialects(YamlFile? datasources) =>
        datasources?.Root is YMap root
            ? root.Entries.Select(e => (e.Value as YMap)?["dialect"] as YScalar).OfType<YScalar>().Select(s => s.Value).Distinct().ToList()
            : [];

    public static void Check(YamlFile? datasources, List<Diagnostic> diags)
    {
        if (datasources == null) return;   // missing file: KARU701 already reported
        if (datasources.Root is not YMap root)
        {
            if (datasources.Root == null && !diags.Any(d => d.File == datasources.Path && d.Severity == Severity.Error))
                diags.Add(Diagnostic.FileError(datasources.Path, Codes.DefaultDatasourceMissing, DefaultMissing));
            return;   // a non-mapping root has been reported by the schema check
        }
        if (root.KeyOf("default") == null)
            diags.Add(Diagnostic.FileError(datasources.Path, Codes.DefaultDatasourceMissing, DefaultMissing));

        foreach (var (key, node) in root.Entries)
        {
            if (node is not YMap entry || entry["dialect"] is not YScalar dialect) continue;
            var shape = Shapes.FirstOrDefault(s => s.Dialect == dialect.Value);
            if (shape.Dialect == null)
            {
                diags.Add(Diagnostic.Error(dialect, Codes.UnsupportedDialect,
                    $"dialect '{dialect.Value}' is not supported; the supported dialects are {SupportedList}"));
                continue;
            }
            var foreign = false;
            foreach (var other in Shapes.Where(s => s.Dialect != shape.Dialect))
                if (entry.KeyOf(other.Key) is { } otherKey)
                {
                    foreign = true;
                    diags.Add(Diagnostic.Error(otherKey, Codes.KeyOfOtherDialect,
                        $"'{other.Key}' belongs to a {other.Dialect} data source; a {shape.Dialect} data source takes '{shape.Key}', " +
                        $"so replace it in '{key.Value}', e.g. {shape.Example}"));
                }
            // A missing key is not reported twice: the foreign key or an unknown key (schema error) already says what to fix.
            var unknown = entry.Entries.Any(e => !AllowedKeys.Contains(e.Key.Value));
            if (!foreign && !unknown && entry.KeyOf(shape.Key) == null)
                diags.Add(Diagnostic.Error(key, Codes.MissingRequired,
                    $"a {shape.Dialect} data source needs '{shape.Key}'; add it to '{key.Value}', e.g. {shape.Example}"));
        }
    }

    const string DefaultMissing =
        "the data source 'default' is required; declare it in infra/datasources.yaml, e.g. default: { dialect: sqlite, file: data/app.db }";
}
