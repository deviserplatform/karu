using Karu.Metamodel;
using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

/// <summary>Rules that JSON Schema cannot express. They run on whatever parts of the files are well-formed and skip
/// the rest, because the schema check has already reported structural problems.</summary>
public static class ModelRules
{
    /// <summary>Checks the model against one dialect's limits (when that dialect is declared).</summary>
    public static void Apply(LoadedModel model, DialectLimits limits) => Apply(model, [limits]);

    /// <summary>Checks the model; field limits come from every entry of <paramref name="known"/> whose dialect is
    /// declared in infra/datasources.yaml, because one model and one snapshot serve all declared data sources.</summary>
    public static void Apply(LoadedModel model, IReadOnlyList<DialectLimits> known)
    {
        var diags = model.Diagnostics;
        var declared = DatasourceRules.DeclaredDialects(model.Datasources);
        IReadOnlyList<DialectLimits> limits = known.Where(l => declared.Contains(l.Dialect))
            .OrderBy(l => l.MaxDecimalPrecision).ToList();
        foreach (var f in model.Features) NameRules.CheckFeatureFolder(f.Item, diags);
        var tables = new Dictionary<string, string>();
        foreach (var f in model.Features)
            if (f.App?.Root is YMap root)
            {
                if (root["entities"] is YMap entities) CheckFeature(f.Folder, entities, limits, tables, diags);
                if (root["queries"] is YMap queries)
                    foreach (var (key, _) in queries.Entries) NameRules.CheckQuery(key, diags);
            }
        ReferenceRules.Check(model, diags);
        ContractRules.Check(model, diags);
        CommandRules.Check(model, limits, diags);
        EventRules.Check(model, diags);
        AccessRules.Check(model, diags);
        ApprovalRules.Check(model, diags);
        RenameRules.CheckRegistries(model, diags);
        DatasourceRules.Check(model.Datasources, diags);
        UiRules.Check(model, diags);
    }

    static void CheckFeature(string feature, YMap entities, IReadOnlyList<DialectLimits> limits, Dictionary<string, string> tables, List<Diagnostic> diags)
    {
        foreach (var (entityKey, entityNode) in entities.Entries)
        {
            NameRules.CheckEntity(feature, entityKey, tables, diags);
            if (entityNode is not YMap entity || entity["fields"] is not YMap fields) continue;
            var columns = new Dictionary<string, string>();
            foreach (var (fieldKey, fieldNode) in fields.Entries)
            {
                NameRules.CheckField(fieldKey, columns, diags, reference: fieldNode is YMap m && m["ref"] != null);
                if (fieldNode is YMap field) FieldRules.Check(fieldKey, field, limits, diags);
            }
            RenameRules.Check(entityKey, fields, diags);
        }
    }
}
