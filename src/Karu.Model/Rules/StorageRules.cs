using System.Text;
using System.Text.RegularExpressions;
using Karu.Metamodel;
using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

/// <summary>Rules for <c>infra/storage/*.yaml</c> (add-storage-mapping design D3 and D6). This part checks that each file
/// belongs to a feature; <see cref="Check"/> takes the binding, completeness, name, column, table, dialect, key-generation and
/// delete-strategy rules (KARU715 to KARU722 and KARU724).</summary>
public static class StorageRules
{
    /// <summary>KARU714: a storage file named after something that is not a feature listed in app.yaml, reported at the file.</summary>
    public static void CheckFileNames(LoadedModel model, List<Diagnostic> diags)
    {
        var listed = ((model.Manifest?.Root as YMap)?["features"] as YSeq)?.Items.OfType<YScalar>().Select(s => s.Value).ToHashSet(StringComparer.Ordinal)
            ?? [];
        foreach (var file in model.Storage)
        {
            var name = Path.GetFileNameWithoutExtension(file.Path);
            if (!listed.Contains(name))
                diags.Add(Diagnostic.FileError(file.Path, Codes.StorageFile, $"'{name}' is not a feature listed in app.yaml"));
        }
    }

    // Duplicated on purpose: group 3 adds Naming.EnsureMappedName to the metamodel with the same rule; the rules here work on the
    // YAML trees and report instead of throwing.
    static readonly Regex MappedNamePattern = new("^[A-Za-z_][A-Za-z0-9_$]*$", RegexOptions.CultureInvariant);

    /// <summary>The storage rules proper (design D6): binding (KARU715), names (KARU717), completeness (KARU716), each column
    /// once (KARU718), each table once (KARU719), dialect (KARU720), key generation (KARU721), managed overrides (KARU722) and
    /// delete strategy with aggregates (KARU724). A storage file or feature file with structural errors is skipped.</summary>
    public static void Check(LoadedModel model, IReadOnlyList<DialectLimits> limits, List<Diagnostic> diags)
    {
        if (model.Storage.Count == 0) return;
        var symbols = CommandRules.Symbols(model);
        var entries = StorageEntries.Read(model, symbols, diags);
        var declared = DatasourceRules.DeclaredDialects(model.Datasources);
        var mappedNames = entries.Where(e => e.Entity != null && e.Mapped).Select(e => e.Entity!.QualifiedName).ToHashSet();
        var tables = new Dictionary<(string Schema, string Table), StorageEntry>();

        foreach (var file in model.Storage.Select(f => f.Path).Distinct())
        {
            var inFile = entries.Where(e => e.File.Path == file).ToList();
            if (inFile.Count == 0) continue;
            var dialect = inFile[0].File.Root is YMap fileRoot ? fileRoot["dialect"] as YScalar : null;
            CheckDialectName(dialect, declared, model, diags);
            foreach (var entry in inFile)
            {
                if (entry.Entity == null)
                {
                    diags.Add(Diagnostic.Error(entry.Key, Codes.StorageBinding,
                        $"the '{entry.Feature.Folder}' feature declares no entity '{entry.Name}'" + Suggestion(entry)));
                    continue;
                }
                if (!entry.Mapped)
                {
                    CheckManaged(entry, diags);
                    continue;
                }
                CheckMapped(entry, symbols, dialect != null, declared, DatasourceRules.NamesOf(model.Datasources, "sqlserver"), tables, diags);
            }
            CheckAggregates(inFile, diags);
        }
        CheckManagedTables(entries, symbols, mappedNames, tables, diags);
    }

    static string Suggestion(StorageEntry entry)
    {
        var s = ReferenceRules.Suggest(entry.Name, entry.Feature.Entities.Keys);
        return s != null ? $"; did you mean '{s}'?" : "";
    }

    // ---- KARU720 (dialect) ----

    static void CheckDialectName(YScalar? dialect, IReadOnlyList<string> declared, LoadedModel model, List<Diagnostic> diags)
    {
        if (dialect == null || model.Datasources?.Root is not YMap || declared.Count == 0 || declared.Contains(dialect.Value)) return;
        diags.Add(Diagnostic.Error(dialect, Codes.StorageDialect,
            $"'{dialect.Value}' is not a dialect that infra/datasources.yaml declares (declared: {string.Join(", ", declared)})"));
    }

    // ---- KARU722 (managed entry with overrides) ----

    static void CheckManaged(StorageEntry entry, List<Diagnostic> diags)
    {
        foreach (var (key, _) in entry.Body.Entries)
            if (key.Value != "mode")
                diags.Add(Diagnostic.Error(key, Codes.ManagedOverride,
                    $"a managed entity keeps its derived names; '{key.Value}' needs 'mode: mapped'"));
    }

    // ---- mapped entries ----

    /// <summary>A column name with the node that wrote it and what it belongs to ("id", "owner", "field", "billing.city").</summary>
    sealed record ColumnUse(string Owner, YScalar At);

    static void CheckMapped(StorageEntry entry, SymbolTable symbols, bool hasDialect, IReadOnlyList<string> declared,
        IReadOnlyList<string> sqlServerSources, Dictionary<(string, string), StorageEntry> tables, List<Diagnostic> diags)
    {
        foreach (var source in sqlServerSources)
            diags.Add(Diagnostic.Error(entry.Key, Codes.NotYetOnDialect,
                $"mapped entity '{entry.Entity!.QualifiedName}' cannot run on sqlserver data source '{source}' yet: mapped entities on SQL Server come in a later Karu release"));

        var body = entry.Body;
        var name = entry.Name;
        var uses = new List<ColumnUse>();
        var listed = new HashSet<string>(StringComparer.Ordinal);   // "field" or "field.part" that have a column
        var hasSqlite = declared.Contains("sqlite");

        void Name(YScalar node) => CheckName(node, diags);
        void PhysicalType(YNode? node)
        {
            if (node is YScalar t && !hasDialect)
                diags.Add(Diagnostic.Error(t, Codes.StorageDialect, "physical types need the file's 'dialect'; add 'dialect: <name>' to the storage file"));
        }

        // names, binding and column occurrences, in document order of the sections
        if (body["schema"] is YScalar schema)
        {
            Name(schema);
            if (hasSqlite) diags.Add(Diagnostic.Error(schema, Codes.StorageDialect, "SQLite has no schemas; 'schema' needs PostgreSQL data sources only"));
        }
        if (body["table"] is YScalar table) Name(table);
        else if (body.KeyOf("table") == null)
            diags.Add(Diagnostic.Error(entry.Key, Codes.StorageIncomplete, $"mapped entity '{name}': 'table' is missing in {entry.File.Path}"));

        var id = body["id"] as YMap;
        if (entry.Entity != null && KeyRules.IsComposite(entry.Entity))
        {
            // A composite-keyed entity has no id entry; its key fields are ordinary entries under columns (add-composite-keys).
            if (body.KeyOf("id") is { } idKey)
                diags.Add(Diagnostic.Error(idKey, Codes.StorageIncomplete,
                    $"mapped entity '{name}': a composite-keyed entity has no 'id:' entry; its key columns go in 'columns:'"));
        }
        else if (id == null) diags.Add(Diagnostic.Error(entry.Key, Codes.StorageIncomplete, $"mapped entity '{name}': 'id' is missing in {entry.File.Path}"));
        else
        {
            if (id["column"] is YScalar idColumn) { Name(idColumn); uses.Add(new ColumnUse("id", idColumn)); }
            else diags.Add(Diagnostic.Error(entry.Key, Codes.StorageIncomplete, $"mapped entity '{name}': 'id' has no column in {entry.File.Path}"));
            PhysicalType(id["type"]);
            CheckKeyGeneration(entry, id["generate"], diags);
            if (id["generate"] is YMap { } generate && generate["sequence"] is YScalar sequence)
            {
                Name(sequence);
                if (hasSqlite) diags.Add(Diagnostic.Error(sequence, Codes.StorageDialect, "sequences need PostgreSQL; a SQLite data source is declared"));
            }
        }

        var isChild = entry.Feature.Children.ContainsKey(name);
        if (body["owner"] is YScalar owner) { Name(owner); uses.Add(new ColumnUse("owner", owner)); }
        else if (isChild && !KeyRules.OwnerIsKeyPart(entry.Entity, entry.Feature.Children[name]))
            diags.Add(Diagnostic.Error(entry.Key, Codes.StorageIncomplete, $"mapped entity '{name}': the owner column is missing in {entry.File.Path}"));

        CheckColumns(entry, symbols, uses, listed, PhysicalType, diags);

        if (body["softDelete"] is YMap soft && soft["column"] is YScalar softColumn)
        {
            Name(softColumn);
            uses.Add(new ColumnUse("softDelete", softColumn));
            PhysicalType(soft["type"]);
        }
        foreach (var item in (body["ignore"] as YSeq)?.Items.OfType<YScalar>() ?? [])
        {
            Name(item);
            uses.Add(new ColumnUse("ignore", item));
        }

        // KARU716: every stored field and part
        if (entry.Entity!.Fields != null)
            foreach (var (fieldKey, fieldNode) in entry.Entity.Fields.Entries)
            {
                if (fieldNode is not YMap field || !HasColumn(field)) continue;
                if (ValueParts(entry, symbols, field) is { } parts)
                {
                    foreach (var part in parts)
                        if (!listed.Contains($"{fieldKey.Value}.{part}"))
                            diags.Add(Diagnostic.Error(entry.Key, Codes.StorageIncomplete,
                                $"mapped entity '{name}': part '{fieldKey.Value}.{part}' has no column in {entry.File.Path}"));
                }
                else if (!listed.Contains(fieldKey.Value))
                    diags.Add(Diagnostic.Error(entry.Key, Codes.StorageIncomplete,
                        $"mapped entity '{name}': field '{fieldKey.Value}' has no column in {entry.File.Path}"));
            }

        // KARU718: each column once
        var first = new Dictionary<string, ColumnUse>(StringComparer.Ordinal);
        foreach (var use in uses)
        {
            if (first.TryGetValue(use.At.Value, out var earlier))
                diags.Add(Diagnostic.Error(use.At, Codes.ColumnTwice, $"column '{use.At.Value}' is already mapped to '{earlier.Owner}'"));
            else first[use.At.Value] = use;
        }

        // KARU719: each table once
        if (body["table"] is YScalar tableNode)
        {
            var key = ((body["schema"] as YScalar)?.Value ?? "", tableNode.Value);
            if (tables.TryGetValue(key, out var other))
            {
                var otherName = other.Feature == entry.Feature ? other.Name : other.Entity!.QualifiedName;
                diags.Add(Diagnostic.Error(tableNode, Codes.TableTwice, $"table '{tableNode.Value}' is already mapped by '{otherName}'"));
            }
            else tables[key] = entry;
        }

        // KARU724: hard delete next to a soft-delete column
        if (body["delete"] is YScalar { Value: "hard" } hard && body["softDelete"] != null)
            diags.Add(Diagnostic.Error(hard, Codes.DeleteStrategy, "hard delete needs soft delete none; remove 'softDelete' or 'delete: hard'"));
    }

    /// <summary>KARU721 (add-record-keys design D7): on a writable entity, <c>generate</c> has to fit the application model's id.
    /// Absent means identity for an int id, default for a generated uuid id and none for an assigned id; an explicit value that
    /// does not fit is reported at the value. A read-only entity's <c>generate</c> is not checked.</summary>
    static void CheckKeyGeneration(StorageEntry entry, YNode? generate, List<Diagnostic> diags)
    {
        if (entry.ReadOnly) return;
        var declaration = KeyDeclaration.Read(entry.Entity!.Body);
        var type = declaration?.Type ?? KeyType.Int;
        var typeName = KeyDeclaration.Name(type);
        var (value, at) = generate switch
        {
            YScalar s => (s.Value, (YNode?)s),
            YMap g when g["sequence"] is YScalar seq => ("sequence", seq),
            _ => (null, null),
        };
        if (at == null) return;
        string? message = null;
        if (declaration is { Assigned: true })
        {
            if (value is "identity" or "default" or "sequence")
                message = $"{entry.Name}'s id is assigned in the application model; use generate: none or leave generate out.";
        }
        else if (value == "none")
            message = $"generate: none means the application assigns the key; declare id: {{ type: {typeName}, assigned: true }} on {entry.Name}.";
        else if (type == KeyType.Uuid && value is "identity" or "sequence")
            message = "A uuid key is generated by a database default; use generate: default.";
        if (message != null) diags.Add(Diagnostic.Error(at, Codes.KeyGeneration, message));
    }

    /// <summary>KARU715 for column keys, plus the column occurrences and the listed fields and parts of the entry.</summary>
    static void CheckColumns(StorageEntry entry, SymbolTable symbols, List<ColumnUse> uses, HashSet<string> listed, Action<YNode?> physicalType, List<Diagnostic> diags)
    {
        if (entry.Body["columns"] is not YMap columns) return;
        foreach (var (key, value) in columns.Entries)
        {
            var fieldName = key.Value;
            if (entry.Entity!.Fields?[fieldName] is not YMap field)
            {
                var s = ReferenceRules.Suggest(fieldName, entry.Entity.Fields?.Entries.Select(e => e.Key.Value) ?? []);
                diags.Add(Diagnostic.Error(key, Codes.StorageBinding, $"'{entry.Name}' has no field '{fieldName}'" + (s != null ? $"; did you mean '{s}'?" : "")));
                continue;
            }
            if (!HasColumn(field))
            {
                diags.Add(Diagnostic.Error(key, Codes.StorageBinding, $"field '{fieldName}' is computed and has no column; remove it from 'columns'"));
                continue;
            }
            if (ValueParts(entry, symbols, field) is { } parts)
            {
                if (value is not YMap partMap) continue;   // the parts are reported as missing
                foreach (var (partKey, partValue) in partMap.Entries)
                {
                    if (!parts.Contains(partKey.Value))
                        diags.Add(Diagnostic.Error(partKey, Codes.StorageBinding, $"field '{fieldName}' has no part '{partKey.Value}'"));
                    else if (partValue is YScalar column)
                    {
                        CheckName(column, diags);
                        uses.Add(new ColumnUse($"{fieldName}.{partKey.Value}", column));
                        listed.Add($"{fieldName}.{partKey.Value}");
                    }
                }
                continue;
            }
            switch (value)
            {
                case YScalar column:
                    CheckName(column, diags);
                    uses.Add(new ColumnUse(fieldName, column));
                    listed.Add(fieldName);
                    break;
                case YMap typed:
                    foreach (var (k, _) in typed.Entries)
                        if (k.Value is not ("column" or "type"))
                            diags.Add(Diagnostic.Error(k, Codes.StorageBinding, $"field '{fieldName}' is not a value field and has no part '{k.Value}'"));
                    if (typed["column"] is YScalar typedColumn)
                    {
                        CheckName(typedColumn, diags);
                        uses.Add(new ColumnUse(fieldName, typedColumn));
                        listed.Add(fieldName);
                    }
                    physicalType(typed["type"]);
                    break;
            }
        }
    }

    /// <summary>A computed field without <c>stored: true</c> has no column; every other field has one.</summary>
    static bool HasColumn(YMap field) =>
        field["computed"] == null || string.Equals((field["stored"] as YScalar)?.Value, "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>The part names of a value field's value object, or null when the field is not a value field or its value object
    /// cannot be found.</summary>
    static HashSet<string>? ValueParts(StorageEntry entry, SymbolTable symbols, YMap field)
    {
        if (field["value"] is not YScalar value || field["type"] != null) return null;
        var text = value.Value;
        var dot = text.IndexOf('.');
        var feature = dot < 0 ? entry.Feature : symbols.Find(text[..dot]);
        var vo = feature?.ValueObjects.GetValueOrDefault(dot < 0 ? text : text[(dot + 1)..]);
        return vo?.Fields == null ? null : vo.Fields.Entries.Select(e => e.Key.Value).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>KARU717: a mapped schema, table or column name.</summary>
    static void CheckName(YScalar node, List<Diagnostic> diags)
    {
        var text = node.Value;
        string? problem = null;
        if (text.Contains('.')) problem = "a dot is not allowed; the schema goes in 'schema'";
        else if (!MappedNamePattern.IsMatch(text)) problem = $"'{text}' is not a valid mapped name (letters, digits, '_' and '$', not starting with a digit)";
        else if (text.StartsWith(Naming.ReservedPrefix, StringComparison.OrdinalIgnoreCase))
            problem = $"the '{Naming.ReservedPrefix}' prefix is reserved for the platform; '{text}' cannot be mapped";
        else if (Encoding.UTF8.GetByteCount(text) > 63) problem = $"'{text}' has more than 63 bytes";
        if (problem != null) diags.Add(Diagnostic.Error(node, Codes.MappedName, problem));
    }

    // ---- KARU719 against managed entities ----

    static void CheckManagedTables(List<StorageEntry> entries, SymbolTable symbols, HashSet<string> mapped,
        Dictionary<(string Schema, string Table), StorageEntry> tables, List<Diagnostic> diags)
    {
        var derived = new Dictionary<string, string>(StringComparer.Ordinal);   // derived table → entity
        foreach (var f in symbols.Features.Where(f => !f.Incomplete))
            foreach (var e in f.Entities.Values)
            {
                if (mapped.Contains(e.QualifiedName)) continue;
                try { derived.TryAdd(Naming.Table(f.Folder, e.Name), e.QualifiedName); }
                catch (ArgumentException) { }
                catch (InvalidOperationException) { }
            }
        foreach (var entry in entries.Where(e => e.Entity != null && e.Mapped))
            if (entry.Body["schema"] == null && entry.Body["table"] is YScalar table && derived.TryGetValue(table.Value, out var managed))
                diags.Add(Diagnostic.Error(table, Codes.TableTwice, $"table '{table.Value}' is the table of managed entity '{managed}'"));
    }

    // ---- KARU724 (aggregates) ----

    static void CheckAggregates(List<StorageEntry> inFile, List<Diagnostic> diags)
    {
        var byName = inFile.Where(e => e.Entity != null).GroupBy(e => e.Name).ToDictionary(g => g.Key, g => g.First());
        foreach (var entry in inFile)
        {
            if (entry.Entity == null || !entry.Mapped) continue;
            if (entry.Feature.Children.ContainsKey(entry.Name) && entry.Body.KeyOf("readOnly") is { } readOnly
                && string.Equals(entry.Text("readOnly"), "true", StringComparison.OrdinalIgnoreCase))
                diags.Add(Diagnostic.Error(readOnly, Codes.DeleteStrategy,
                    $"'readOnly' is set on the aggregate root only; '{entry.Name}' follows its root"));
        }
        foreach (var rootGroup in inFile.Select(e => e.Feature).Distinct()
            .SelectMany(f => f.Children.GroupBy(c => c.Value.Root).Select(g => (Feature: f, Root: g.Key, Children: g.Select(c => c.Key).ToList()))))
        {
            byName.TryGetValue(rootGroup.Root, out var root);
            var rootMapped = root is { Mapped: true } && root.Feature == rootGroup.Feature;
            var members = rootGroup.Children.Select(c => byName.TryGetValue(c, out var m) && m.Feature == rootGroup.Feature ? m : null).ToList();
            var childNames = rootGroup.Children;
            if (rootMapped && members.Any(m => m is not { Mapped: true }))
            {
                var unmapped = childNames.Where((c, i) => members[i] is not { Mapped: true });
                diags.Add(Diagnostic.Error(root!.Key, Codes.DeleteStrategy,
                    $"an aggregate must be all managed or all mapped; '{rootGroup.Root}' is mapped and {string.Join(", ", unmapped.Select(c => $"'{c}'"))} {(unmapped.Count() == 1 ? "is" : "are")} managed"));
                continue;
            }
            if (!rootMapped)
            {
                foreach (var m in members.OfType<StorageEntry>().Where(m => m.Mapped))
                    diags.Add(Diagnostic.Error(m.Key, Codes.DeleteStrategy,
                        $"an aggregate must be all managed or all mapped; '{m.Name}' is mapped and its root '{rootGroup.Root}' is managed"));
                continue;
            }
            var behaviour = Behaviour(root!);
            foreach (var m in members.OfType<StorageEntry>())
                if (Behaviour(m) != behaviour)
                    diags.Add(Diagnostic.Error(m.Key, Codes.DeleteStrategy,
                        $"the members of the '{rootGroup.Root}' aggregate must share one delete behaviour; '{rootGroup.Root}' has {behaviour} and '{m.Name}' has {Behaviour(m)}"));
        }
    }

    static string Behaviour(StorageEntry e) =>
        e.Body["softDelete"] != null ? "soft delete" : e.Text("delete") == "hard" ? "hard delete" : "disabled deletes";
}
