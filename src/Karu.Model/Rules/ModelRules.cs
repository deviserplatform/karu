using Karu.Metamodel;
using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

/// <summary>Rules that JSON Schema cannot express. They run on whatever parts of the files are well-formed and skip
/// the rest, because the schema check has already reported structural problems.</summary>
public static class ModelRules
{
    public static void Apply(LoadedModel model, DialectLimits limits)
    {
        var diags = model.Diagnostics;
        foreach (var f in model.Features) NameRules.CheckFeatureFolder(f.Item, diags);
        var tables = new Dictionary<string, string>();
        foreach (var f in model.Features)
            if (f.App?.Root is YMap root && root["entities"] is YMap entities)
                CheckFeature(f.Folder, entities, limits, tables, diags);
        DatasourceRules.Check(model.Datasources, limits, diags);
    }

    static void CheckFeature(string feature, YMap entities, DialectLimits limits, Dictionary<string, string> tables, List<Diagnostic> diags)
    {
        foreach (var (entityKey, entityNode) in entities.Entries)
        {
            NameRules.CheckEntity(feature, entityKey, tables, diags);
            if (entityNode is not YMap entity || entity["fields"] is not YMap fields) continue;
            var columns = new Dictionary<string, string>();
            foreach (var (fieldKey, fieldNode) in fields.Entries)
            {
                NameRules.CheckField(fieldKey, columns, diags);
                if (fieldNode is YMap field) FieldRules.Check(fieldKey, field, limits, diags);
            }
        }
    }
}
