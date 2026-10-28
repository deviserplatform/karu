using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

static class DatasourceRules
{
    public static void Check(YamlFile? datasources, DialectLimits limits, List<Diagnostic> diags)
    {
        if (datasources?.Root is not YMap root || root["default"] is not YMap def) return;
        if (def["dialect"] is YScalar { } dialect && dialect.Value != "sqlite")
            diags.Add(Diagnostic.Error(dialect, Codes.UnsupportedDialect,
                $"dialect '{dialect.Value}' is not supported; only sqlite is supported"));
    }
}
