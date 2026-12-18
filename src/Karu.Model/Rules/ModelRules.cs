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
        // Short and typed fields become long-form fields before any rule reads them (add-field-types design D5).
        FieldTypeExpansion.Apply(model, limits);
        // Snapshot fields take the long form of their source (add-reference-snapshot design D2).
        SnapshotRules.Apply(model);
        // Collection commands get their input from the child entity before any rule reads it (add-collection-commands D4).
        CollectionCommandRules.Apply(model);
        foreach (var f in model.Features) NameRules.CheckFeatureFolder(f.Item, diags);
        var tables = new Dictionary<string, string>();
        var symbols = CommandRules.Symbols(model);
        for (var i = 0; i < model.Features.Count; i++)
        {
            var f = model.Features[i];
            if (f.App?.Root is not YMap root) continue;
            var symbol = symbols.Features[i];
            if (root["valueObjects"] is YMap valueObjects) ValueObjectRules.Check(symbol, valueObjects, limits, diags);
            if (root["entities"] is YMap entities) CheckFeature(f.Folder, entities, symbols, symbol, limits, tables, diags);
            if (root["queries"] is YMap queries)
                foreach (var (key, _) in queries.Entries) NameRules.CheckQuery(key, diags);
        }
        ReferenceRules.Check(model, diags);
        ContractRules.Check(model, diags);
        var ports = CommandRules.Symbols(model);
        PortRules.Check(model, ports, diags);
        UsesRules.Check(model, ports, diags);
        ConnectorBindingRules.Check(model, ports, diags);
        CommandRules.Check(model, limits, diags);
        FieldConditionRules.Check(model, diags);
        SnapshotRules.Check(model, diags);
        RowFilterRules.Check(model, diags);
        OwnershipRules.Check(model, diags);
        KeyRules.Check(model, limits, diags);
        EventRules.Check(model, diags);
        SqlQueryRules.Check(model, diags);
        SqlFileRules.Check(model, diags);
        AccessRules.Check(model, diags);
        IdentityRules.Check(model, diags);
        ApprovalRules.Check(model, diags);
        EscalationRules.Check(model, diags);
        JobRules.Check(model, diags);
        NotificationRules.Check(model, diags);
        NotificationBindingRules.Check(model, diags);
        RenameRules.CheckRegistries(model, diags);
        DatasourceRules.Check(model.Datasources, HasMappedEntity(model), HasSqlQuery(model), diags);
        UiRules.Check(model, diags);
        ScenarioRules.Check(model, diags);
        StorageRules.CheckFileNames(model, diags);
        StorageRules.Check(model, limits, diags);
        StorageWriteRules.Check(model, diags);
    }

    /// <summary>Whether any entity is mapped (storage mode), for KARU726; problems in the storage files are reported elsewhere.</summary>
    static bool HasMappedEntity(LoadedModel model) =>
        model.Storage.Count > 0 &&
        StorageEntries.Read(model, CommandRules.Symbols(model), []).Any(e => e.Entity != null && e.Mapped);

    /// <summary>Whether any feature declares a <c>kind: sql</c> query (a query with a <c>sql</c> key), for KARU202 on a sqlserver data source.</summary>
    static bool HasSqlQuery(LoadedModel model) =>
        model.Features.Any(f => f.App?.Root is YMap root && root["queries"] is YMap queries &&
            queries.Entries.Any(q => q.Value is YMap query && query["sql"] is YScalar));

    static void CheckFeature(string feature, YMap entities, SymbolTable symbols, FeatureSymbols symbol, IReadOnlyList<DialectLimits> limits,
        Dictionary<string, string> tables, List<Diagnostic> diags)
    {
        foreach (var (entityKey, entityNode) in entities.Entries)
        {
            NameRules.CheckEntity(feature, entityKey, tables, diags);
            if (entityNode is not YMap entity || entity["fields"] is not YMap fields) continue;
            var columns = new Dictionary<string, string>();
            // A child's owner column (customer_id) is taken unless a field has the owner's own name (reported by AggregateRules).
            if (symbol.Children.TryGetValue(entityKey.Value, out var owner) && fields.KeyOf(AggregateRules.OwnerField(owner.Root)) == null)
                columns[Naming.SnakeCase(AggregateRules.OwnerField(owner.Root)) + "_id"] = AggregateRules.OwnerField(owner.Root);
            foreach (var (fieldKey, fieldNode) in fields.Entries)
            {
                var valueField = fieldNode is YMap v && v.KeyOf("value") != null && v.KeyOf("type") == null && v.KeyOf("ref") == null;
                NameRules.CheckField(fieldKey, columns, diags, reference: fieldNode is YMap m && m["ref"] != null, value: valueField);
                if (valueField && ValueObjectRules.OfField(symbols, symbol, fieldNode)?.Fields is { } parts)
                    NameRules.CheckPartColumns(fieldKey, parts, columns, diags);
                if (fieldNode is YMap field) FieldRules.Check(fieldKey, field, limits, diags);
            }
            RenameRules.Check(entityKey, fields, diags);
        }
    }
}
