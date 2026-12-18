using Karu.Metamodel;
using Karu.Metamodel.Infra;
using Karu.Metamodel.Ui;
using Karu.Model.Diagnostics;
using Karu.Model.Rules;
using Karu.Model.Yaml;

namespace Karu.Model;

/// <summary>The outcome of building: either a metamodel (no errors) or only diagnostics. <see cref="Ui"/> holds the UI
/// overrides next to the application metamodel; it is <see cref="UiOverrides.Empty"/> when no feature has a UI file
/// or when building failed.</summary>
public sealed record BuildResult(AppModel? Model, IReadOnlyList<Diagnostic> Diagnostics)
{
    public UiOverrides Ui { get; init; } = UiOverrides.Empty;

    /// <summary>The identity from infra/identity.yaml, kept apart from the application metamodel; null when the model
    /// has no identity file or when building failed.</summary>
    public IdentityDef? Identity { get; init; }

    /// <summary>The notification channel binding from infra/notifications.yaml, or <see cref="NotificationBindingDef.Default"/>
    /// when the model has no such file. Kept apart from the application metamodel; never null once building succeeded, and
    /// <see cref="NotificationBindingDef.Default"/> when building failed.</summary>
    public NotificationBindingDef Notifications { get; init; } = NotificationBindingDef.Default;

    /// <summary>The port bindings from infra/connectors.yaml, or <see cref="ConnectorBindingDef.Empty"/> when the model has no
    /// such file. Kept apart from the application metamodel; never null, and <see cref="ConnectorBindingDef.Empty"/> when
    /// building failed.</summary>
    public ConnectorBindingDef Connectors { get; init; } = ConnectorBindingDef.Empty;

    /// <summary>The jobs and job contracts from infra/jobs.yaml, or <see cref="JobBindingDef.Empty"/> when the model has no
    /// such file. Kept apart from the application metamodel; never null, and <see cref="JobBindingDef.Empty"/> when building
    /// failed.</summary>
    public JobBindingDef Jobs { get; init; } = JobBindingDef.Empty;

    public bool HasErrors => Diagnostics.Any(d => d.Severity == Severity.Error);
}

/// <summary>Turns a loaded, valid model into the immutable metamodel. Never builds a partial metamodel.</summary>
public static partial class MetamodelBuilder
{
    /// <summary>Loads <paramref name="folder"/> and builds the metamodel when loading reported no errors.</summary>
    public static BuildResult Build(string folder, DialectLimits? limits) => Build(ModelLoader.Load(folder, limits));

    /// <summary>Loads <paramref name="folder"/> with the limits of every known dialect (default
    /// <see cref="DialectLimits.Known"/>) and builds the metamodel when loading reported no errors.</summary>
    public static BuildResult Build(string folder, IReadOnlyList<DialectLimits>? known = null) => Build(ModelLoader.Load(folder, known));

    public static BuildResult Build(LoadedModel loaded)
    {
        var diagnostics = loaded.Diagnostics.ToArray();
        if (loaded.HasErrors) return new BuildResult(null, diagnostics);
        var model = BuildModel(loaded);
        return new BuildResult(model, diagnostics) { Ui = BuildUi(loaded, model), Identity = BuildIdentity(loaded),
            Notifications = BuildNotificationBinding(loaded), Connectors = BuildConnectorBinding(loaded),
            Jobs = BuildJobBinding(loaded) };
    }

    // ---- UI overrides (the UI rules have already checked every reference) ----

    static UiOverrides BuildUi(LoadedModel loaded, AppModel model)
    {
        // Declared page names per feature folder, so navigation items into other features resolve too.
        var declared = loaded.Features.ToDictionary(f => f.Folder,
            f => ((f.Ui?.Root as YMap)?["pages"] as YMap)?.Entries.Select(e => e.Key.Value).ToHashSet() ?? []);
        var features = new List<FeatureUi>();
        foreach (var f in loaded.Features)
            if (f.Ui?.Root is YMap root)
                features.Add(BuildFeatureUi(f.Folder, root, model, declared));
        return features.Count == 0 ? UiOverrides.Empty : new UiOverrides(features);
    }

    static FeatureUi BuildFeatureUi(string feature, YMap root, AppModel model, IReadOnlyDictionary<string, HashSet<string>> declared)
    {
        var pages = new List<PageDef>();
        foreach (var (key, node) in (root["pages"] as YMap)?.Entries ?? [])
        {
            var p = (YMap)node;
            var template = Text(p["template"]) == "detail" ? PageTemplate.Detail : PageTemplate.List;
            GridDef? grid = null;
            if (p["grid"] is YMap g)
            {
                var query = Qualify(feature, Text(g["query"]));
                var columns = g["columns"] is YSeq cs
                    ? cs.Items.Select(Text).ToArray()
                    : FindQuery(model, query)?.Select.ToArray()
                        ?? FindSqlQuery(model, query)?.Columns.Select(c => c.Name).ToArray() ?? [];
                grid = new GridDef(query, columns, (g["userFilters"] as YSeq)?.Items.Select(Text).ToArray() ?? []);
            }
            FormDef? form = null;
            if (p["form"] is YMap fm)
            {
                var sections = ((fm["sections"] as YSeq)?.Items ?? [])
                    .Select(s => (YMap)s)
                    .Select(s => new SectionDef(Text(s["title"]), ((YSeq)s["fields"]!).Items.Select(Text).ToArray(),
                        OptionalText(s["layout"]) ?? SectionLayout.Grid))
                    .ToArray();
                form = new FormDef(Qualify(feature, Text(fm["entity"])), sections);
            }
            // A grid on a sql query is a report: the rules refuse views there (KARU411), so Views is never called for it.
            var views = template == PageTemplate.List && grid != null && p["views"] is YMap vs && FindSqlQuery(model, grid.Query) == null
                ? Views(key.Value, vs, grid.Query, model)
                : [];
            var related = ((p["related"] as YSeq)?.Items ?? []).Cast<YMap>().Select(block =>
            {
                var query = Qualify(feature, Text(block["query"]));
                var columns = (block["columns"] as YSeq)?.Items.Select(Text).ToArray() ?? FindQuery(model, query)?.Select.ToArray() ?? [];
                return new RelatedGridDef(Text(block["title"]), query, Text(block["parameter"]), columns);
            }).ToArray();
            pages.Add(new PageDef(key.Value, feature, template, grid, form) { Views = views, Related = related });
        }

        List<NavGroupDef>? navigation = null;
        if (root["navigation"] is YSeq nav)
        {
            navigation = new List<NavGroupDef>();
            foreach (var group in nav.Items.Cast<YMap>())
            {
                var items = ((YSeq)group["items"]!).Items
                    .Select(i => i is YMap m ? NavItem(feature, Text(m["page"]), declared, model, entityItem: false) with { View = OptionalText(m["view"]) }
                                             : NavItem(feature, Text(i), declared, model, entityItem: true))
                    .ToArray();
                navigation.Add(new NavGroupDef(Text(group["label"]), items) { Icon = OptionalText(group["icon"]) });
            }
        }
        var actions = ((root["actions"] as YMap)?.Entries ?? [])
            .Select(e => (Command: e.Key.Value, Hint: e.Value as YMap))
            .Select(a => new ActionHintDef(a.Command, OptionalText(a.Hint?["intent"]), Bool(a.Hint?["confirm"]), Bool(a.Hint?["hidden"])))
            .ToArray();
        return new FeatureUi(feature, pages, navigation) { Actions = actions };
    }

    static SqlQueryDef? FindSqlQuery(AppModel model, string qualified) =>
        model.SqlQueries.FirstOrDefault(q => q.QualifiedName == qualified);

    static QueryDef? FindQuery(AppModel model, string qualified) =>
        model.Queries.FirstOrDefault(q => q.QualifiedName == qualified);

    /// <summary>Resolves a navigation item (Name or Feature.Name) to a page: a declared page of the target feature, a
    /// computed page name, or (for a bare item, not <c>{ page }</c>) an entity, which means its <c>&lt;Entity&gt;List</c>.</summary>
    static NavItemDef NavItem(string feature, string item, IReadOnlyDictionary<string, HashSet<string>> declared, AppModel model, bool entityItem)
    {
        var target = feature;
        var name = item;
        var dot = item.IndexOf('.');
        if (dot >= 0)
        {
            var qualifier = item[..dot];
            name = item[(dot + 1)..];
            target = model.Features.FirstOrDefault(f => f.Qualifier == qualifier)?.Name ?? qualifier;
        }
        var isDeclaredPage = declared.TryGetValue(target, out var names) && names.Contains(name);
        if (!isDeclaredPage && entityItem && model.Features.FirstOrDefault(f => f.Name == target)?.Entities.Any(e => e.Name == name) == true)
            return new NavItemDef(target, name + "List");
        return new NavItemDef(target, name);
    }

    /// <summary>The views of a list page in declaration order, each condition read on the grid query's source entity
    /// (shorthand → eq / in, several keys → all). The UI rules have checked them; anything else throws.</summary>
    static IReadOnlyList<ViewDef> Views(string page, YMap views, string query, AppModel model)
    {
        var source = FindQuery(model, query)?.From is { } from ? model.FindEntity(from) : null;
        if (source == null) throw new InvalidOperationException($"Unvalidated grid query '{query}' of page '{page}'");
        var entities = model.Entities.ToDictionary(e => e.QualifiedName);
        return views.Entries
            .Select(e => new ViewDef(e.Key.Value,
                Condition(source, ((YMap)e.Value)["where"]!, $"view '{e.Key.Value}' of page '{page}'", entities)))
            .ToArray();
    }

    static AppModel BuildModel(LoadedModel loaded)
    {
        var manifest = (YMap)loaded.Manifest!.Root!;
        var name = Text(manifest["name"]);
        var label = manifest["label"] is YScalar l ? l.Value : name;
        var roles = (manifest["roles"] as YSeq)?.Items.Select(Text).ToArray() ?? [];

        // Qualifier (Catalogue) → folder (catalogue), to compute reference targets without object cycles.
        var folders = loaded.Features.ToDictionary(f => Naming.PascalCase(f.Folder), f => f.Folder);

        // Value objects first: entity fields of any feature may hold them (Customers.Address).
        var valueObjects = new Dictionary<string, ValueObjectDef>();
        var featureValueObjects = new Dictionary<string, List<ValueObjectDef>>();
        foreach (var f in loaded.Features)
        {
            var list = featureValueObjects[f.Folder] = [];
            foreach (var (key, node) in ((f.App!.Root as YMap)?["valueObjects"] as YMap)?.Entries ?? [])
            {
                var vo = BuildValueObject(f.Folder, key.Value, (YMap)node, folders);
                list.Add(vo);
                valueObjects[vo.QualifiedName] = vo;
            }
        }

        // Storage files (add-storage-mapping): which entities are mapped, and to what.
        var storage = ReadStorage(loaded);

        var built = new List<(LoadedFeature Feature, List<EntityDef> Entities)>();
        foreach (var f in loaded.Features)
        {
            var entities = new List<EntityDef>();
            if (f.App!.Root is YMap root && root["entities"] is YMap map)
            {
                var machines = StateMachinesByEntity(root);
                var permissions = root["permissions"] as YMap;
                var owners = OwnersByChild(f.Folder, map);
                foreach (var (key, node) in map.Entries)
                    entities.Add(BuildEntity(f.Folder, key.Value, (YMap)node, folders,
                        machines.GetValueOrDefault(key.Value) ?? [], permissions?[key.Value] as YMap, valueObjects,
                        owners.TryGetValue(key.Value, out var owner) ? owner : null, storage));
            }
            built.Add((f, entities));
        }

        // readonlyWhen paths may run through references into other features, so they resolve once every entity exists.
        var byName = built.SelectMany(b => b.Entities).ToDictionary(e => e.QualifiedName);
        // So do snapshot paths (add-reference-snapshot design D2).
        ResolveSnapshots(built, byName);
        for (var i = 0; i < built.Count; i++)
        {
            var (f, entities) = built[i];
            if ((f.App!.Root as YMap)?["entities"] is not YMap map) continue;
            for (var j = 0; j < entities.Count; j++)
            {
                // Field requiredWhen / readonlyWhen: a condition that does not resolve stays null (the rules report it).
                if (WithFieldConditions(entities[j], (map[entities[j].Name] as YMap)?["fields"] as YMap, byName) is { } withConditions)
                {
                    entities[j] = withConditions;
                    byName[withConditions.QualifiedName] = withConditions;
                }
                if ((map[entities[j].Name] as YMap)?["readonlyWhen"] is { } w)
                {
                    var entity = entities[j] with { ReadonlyWhen = Condition(entities[j], w, $"entity '{entities[j].Name}' readonlyWhen", byName) };
                    entities[j] = entity;
                    byName[entity.QualifiedName] = entity;
                }
                // A YAML row filter (add-yaml-row-filters) is a condition on the entity's own paths; the rules have checked it.
                if ((map[entities[j].Name] as YMap)?["rowFilter"] is YMap { } filter && filter["where"] is { } where)
                {
                    var entity = entities[j] with
                    {
                        RowFilterWhere = new RowFilterDef(
                            Condition(entities[j], where, $"entity '{entities[j].Name}' rowFilter", byName), Roles(filter["staff"])),
                    };
                    entities[j] = entity;
                    byName[entity.QualifiedName] = entity;
                }
                // A collection's readonlyWhen is a condition on its root.
                if (((map[entities[j].Name] as YMap)?["children"] as YMap) is { } kids
                    && entities[j].Children.Any(c => (kids[c.Name] as YMap)?["readonlyWhen"] != null))
                {
                    var root = entities[j];
                    var entity = root with
                    {
                        Children = root.Children.Select(c => (kids[c.Name] as YMap)?["readonlyWhen"] is { } cw
                            ? c with { ReadonlyWhen = Condition(root, cw, $"collection '{c.Name}' of entity '{root.Name}' readonlyWhen", byName) }
                            : c).ToArray(),
                    };
                    entities[j] = entity;
                    byName[entity.QualifiedName] = entity;
                }
            }
        }

        var features = new List<FeatureDef>();
        foreach (var (f, entities) in built)
        {
            var queries = new List<QueryDef>();
            var commands = new List<CommandDef>();
            var contracts = new List<ContractDef>();
            var events = new List<EventDef>();
            var subscribers = new List<SubscriberDef>();
            if (f.App!.Root is YMap root)
            {
                if (root["contracts"] is YMap cts)
                    foreach (var (key, node) in cts.Entries)
                        if (BuildContract(f.Folder, key.Value, (YMap)node) is { } contract) contracts.Add(contract);
                if (root["events"] is YMap evs)
                    foreach (var (key, node) in evs.Entries)
                        events.Add(BuildEvent(f.Folder, key.Value, node as YMap));
                if (root["subscribers"] is YSeq subs)
                    foreach (var node in subs.Items)
                        subscribers.Add(BuildSubscriber(f.Folder, (YMap)node));
                if (root["queries"] is YMap map)
                    foreach (var (key, node) in map.Entries)
                        if (!IsSqlQuery((YMap)node)) queries.Add(BuildQuery(f.Folder, key.Value, (YMap)node, byName));
                if (root["commands"] is YMap cmds)
                    foreach (var (key, node) in cmds.Entries)
                        commands.Add(BuildCommand(f.Folder, key.Value, (YMap)node, root["permissions"] as YMap, byName, folders, storage));
            }
            features.Add(new FeatureDef(f.Folder, Naming.PascalCase(f.Folder), entities, queries)
            {
                ValueObjects = featureValueObjects[f.Folder],
                SqlQueries = f.App!.Root is YMap sqlRoot ? BuildSqlQueries(f, sqlRoot, byName) : [],
                Commands = commands, Contracts = contracts, Events = events, Subscribers = subscribers,
                Approvals = f.App!.Root is YMap approvalRoot
                    ? BuildApprovals(f.Folder, approvalRoot, byName, contracts) : [],
                Notifications = f.App!.Root is YMap notificationRoot ? BuildNotifications(f.Folder, notificationRoot) : [],
                Ports = f.App!.Root is YMap portRoot ? BuildPorts(f.Folder, portRoot, valueObjects) : [],
            });
        }

        var sources = ((YMap)loaded.Datasources!.Root!).Entries
            .Select(e => (Name: e.Key.Value, Entry: (YMap)e.Value))
            .Select(e => new DataSourceDef(e.Name, Text(e.Entry["dialect"]), OptionalText(e.Entry["file"]), OptionalText(e.Entry["connectionEnv"]), OptionalText(e.Entry["platformSchema"]), OptionalText(e.Entry["readOnlyConnectionEnv"])))
            .ToList();
        var model = new AppModel(name, label, features, sources) { Roles = roles };
        EnsureContractUses(model);
        return model;
    }

    // ---- value objects and aggregates (validated by ValueObjectRules and AggregateRules) ----

    /// <summary>A value object with its scalar parts in declaration order; part labels use the key
    /// <c>&lt;feature&gt;.&lt;ValueObject&gt;.&lt;part&gt;</c>.</summary>
    static ValueObjectDef BuildValueObject(string feature, string name, YMap node, IReadOnlyDictionary<string, string> folders)
    {
        var parts = new List<FieldDef>();
        foreach (var (key, f) in ((YMap)node["fields"]!).Entries)
        {
            var part = (YMap)f;
            if (part["ref"] != null || part["value"] != null || part["computed"] != null || part["unique"] != null)
                throw new InvalidOperationException($"Unvalidated field '{key.Value}' of value object '{name}': not a scalar part");
            parts.Add(BuildField(feature, name, key.Value, part, folders));
        }
        return new ValueObjectDef(feature, name, parts);
    }

    /// <summary>The root and collection of every child entity declared in <paramref name="entities"/>'
    /// <c>children</c>, keyed by the child's entity name. Children are entities of the root's own feature.</summary>
    static Dictionary<string, (OwnerDef Owner, string RootName)> OwnersByChild(string feature, YMap entities)
    {
        var owners = new Dictionary<string, (OwnerDef, string)>();
        foreach (var (root, node) in entities.Entries)
            foreach (var (collection, child) in ((node as YMap)?["children"] as YMap)?.Entries ?? [])
            {
                var name = ChildEntityName(child);
                var ownFeature = !name.Contains('.') || name[..name.IndexOf('.')] == Naming.PascalCase(feature);
                if (!ownFeature || entities[ChildLocal(name)] == null)
                    throw new InvalidOperationException($"Unvalidated child '{name}' of '{root.Value}.{collection.Value}': not an entity of feature {feature}");
                if (!owners.TryAdd(ChildLocal(name), (new OwnerDef(Qualify(feature, root.Value), collection.Value), root.Value)))
                    throw new InvalidOperationException($"Unvalidated child '{name}': it is in two collections");
            }
        return owners;
    }

    /// <summary>The child entity of a collection: <c>addresses: CustomerAddress</c> or <c>{ entity: CustomerAddress }</c>.</summary>
    static string ChildEntityName(YNode child) => child is YMap m ? Text(m["entity"]) : Text(child);

    static string ChildLocal(string name) => name.Contains('.') ? name[(name.IndexOf('.') + 1)..] : name;

    static EntityDef BuildEntity(string feature, string entity, YMap node, IReadOnlyDictionary<string, string> folders,
        IReadOnlyList<StateMachineDef> machines, YMap? permissions, IReadOnlyDictionary<string, ValueObjectDef> valueObjects,
        (OwnerDef Owner, string RootName)? owner, StorageIndex? storage = null)
    {
        var map = storage?.For(Qualify(feature, entity));
        var fields = (YMap)node["fields"]!;
        var stateFields = machines.Select(m => m.Field).ToHashSet();
        var ownership = node["ownership"] as YMap;
        if (OptionalText(ownership?["field"]) is { } ownedBy) stateFields.Add(ownedBy); // platform-set: read-only like a state field
        var defs = new List<FieldDef>();
        foreach (var (key, f) in fields.Entries)
            defs.Add(f is YMap fm && fm["value"] is YScalar v
                ? BuildValueField(feature, entity, key.Value, fm, v, valueObjects, map)
                : BuildField(feature, entity, key.Value, (YMap)f, folders, readOnly: stateFields.Contains(key.Value), map: map, storage: storage));
        var children = ((node["children"] as YMap)?.Entries ?? [])
            .Select(c => new ChildCollectionDef(c.Key.Value, Qualify(feature, ChildLocal(ChildEntityName(c.Value))),
                Label.ForField(feature, entity, c.Key.Value), Key: OptionalText((c.Value as YMap)?["key"])))
            .ToArray();
        var compositeKey = BuildCompositeKey(node, defs);
        FieldDef? ownerField = null;
        // A composite child whose key has the reference to its root: that key part is the owner, with no hidden owner column.
        if (owner is { } keyed && compositeKey?.Parts.FirstOrDefault(p => p.Target?.QualifiedName == keyed.Owner.Root) is { } ownerPart)
            ownerField = ownerPart;
        else if (owner is { } o)
        {
            var rootName = o.RootName;
            var rootTarget = (storage ?? StorageIndex.Empty).Target(o.Owner.Root, Naming.Table(feature, rootName));
            ownerField = map == null ? FieldDef.ForOwner(feature, entity, rootName, rootTarget)
                : FieldDef.ForOwner(feature, entity, rootName, rootTarget, map.Owner ?? Naming.ReferenceColumn(char.ToLowerInvariant(rootName[0]) + rootName[1..]));
        }
        var (idKey, mappedId) = compositeKey != null ? (compositeKey, null) : BuildKey(KeyDeclaration.Read(node), map);
        return new EntityDef(feature, entity, defs, Bool(node["aggregate"]), children, owner?.Owner, ownerField,
            map?.Storage, map == null ? null : map.Table ?? Naming.Table(feature, entity), mappedId, idKey)
        {
            RenamedFrom = OptionalText(node["renamedFrom"]) is { } old ? Qualify(feature, old) : null,
            StateMachines = machines,
            RowFilter = node["rowFilter"] is YScalar && OptionalText(node["rowFilter"]) is { } rowFilter ? Qualify(feature, rowFilter) : null,
            Ownership = ownership == null ? null
                : new OwnershipDef(OptionalText(ownership["field"]), OptionalText(ownership["via"]), Roles(ownership["staff"])),
            Rules = RuleNames(feature, node["rules"]),
            Permissions = permissions == null ? EntityPermissions.None : new EntityPermissions(
                Roles(permissions["read"]), Roles(permissions["create"]), Roles(permissions["update"]), Roles(permissions["delete"])),
        };
    }

    /// <summary>A value field (<c>billing: { value: Address, required: true }</c>) with its parts.</summary>
    static FieldDef BuildValueField(string feature, string entity, string name, YMap f, YScalar value,
        IReadOnlyDictionary<string, ValueObjectDef> valueObjects, EntityStorageMap? map = null)
    {
        if (f["type"] != null || f["ref"] != null || f["unique"] != null || f["computed"] != null || f["stored"] != null)
            throw new InvalidOperationException($"Unvalidated value field '{name}' of '{entity}': type, ref, unique or computed");
        var qualified = Qualify(feature, value.Value);
        var vo = valueObjects.GetValueOrDefault(qualified)
            ?? throw new InvalidOperationException($"Unvalidated value object '{qualified}' of field '{name}' of '{entity}'");
        return FieldDef.ForValue(name, Label.ForField(feature, entity, name), vo, required: Bool(f["required"]),
            renamedFrom: OptionalText(f["renamedFrom"]),
            partColumns: map == null ? null : PartColumns(map.Columns.GetValueOrDefault(name)));
    }

    /// <param name="map">The storage map of the entity when it is mapped: the field takes its column and physical type from it.</param>
    /// <param name="storage">The storage of every entity, so a reference carries its target's schema, table and key column.</param>
    static FieldDef BuildField(string feature, string entity, string name, YMap f, IReadOnlyDictionary<string, string> folders,
        bool readOnly = false, bool commandInput = false, EntityStorageMap? map = null, StorageIndex? storage = null)
    {
        var mapped = map?.Columns.GetValueOrDefault(name);
        var mappedColumn = mapped?.Column;
        var fieldLabel = Label.ForField(feature, entity, name);
        // computed and stored (ContractRules has checked them; the guards below only refuse unvalidated input).
        var computed = OptionalText(f["computed"]) is { } c ? Qualify(feature, c) : null;
        var stored = Bool(f["stored"]);
        if (commandInput && (f["computed"] != null || f["stored"] != null))
            throw new InvalidOperationException($"Unvalidated computed or stored on input '{name}' of command '{entity}'");
        if (f["stored"] != null && computed == null)
            throw new InvalidOperationException($"Unvalidated stored without computed on field '{name}' of '{entity}'");
        if (computed != null && (f["required"] != null || f["ref"] != null || OptionalText(f["type"]) == "enum"))
            throw new InvalidOperationException($"Unvalidated computed field '{name}' of '{entity}': required, ref or enum");
        readOnly |= computed != null || Rules.SnapshotRules.IsSnapshot(f);
        if (f["ref"] is YScalar r)
        {
            var qualified = Qualify(feature, r.Value);
            var dot = qualified.IndexOf('.');
            var target = (storage ?? StorageIndex.Empty).Target(qualified, Naming.Table(folders[qualified[..dot]], qualified[(dot + 1)..]));
            return new FieldDef(name, FieldType.Ref, mappedColumn ?? Naming.ReferenceColumn(name), fieldLabel,
                required: Bool(f["required"]), readOnly: readOnly, target: target, renamedFrom: OptionalText(f["renamedFrom"]),
                computed: computed, stored: stored, physicalType: mapped?.Type, mapped: map != null);
        }
        var type = Rules.FieldRules.TypeOf(Text(f["type"]))
            ?? throw new InvalidOperationException($"Unvalidated field type '{Text(f["type"])}'");
        var values = (f["values"] as YSeq)?.Items.OfType<YScalar>().Select(v => v.Value).ToArray() ?? [];
        return new FieldDef(
            name, type, mappedColumn ?? Naming.Column(name), fieldLabel,
            required: Bool(f["required"]), unique: Bool(f["unique"]),
            min: Number(f["min"]), max: Number(f["max"]),
            enumValues: values,
            enumLabels: values.Select(v => Label.ForEnumValue(feature, entity, name, v)).ToArray(),
            precision: (int?)Number(f["precision"]) ?? FieldDef.DefaultPrecision,
            scale: (int?)Number(f["scale"]) ?? FieldDef.DefaultScale,
            readOnly: readOnly,
            defaultValue: OptionalText(f["default"]),
            renamedFrom: OptionalText(f["renamedFrom"]),
            computed: computed, stored: stored, physicalType: mapped?.Type, mapped: map != null);
    }

    // ---- state machines, commands and permissions (validated by CommandRules and AccessRules) ----

    /// <summary>The feature's <c>stateMachines</c> by entity name (<c>Product.status</c> → Product), in declaration order.</summary>
    static Dictionary<string, List<StateMachineDef>> StateMachinesByEntity(YMap root)
    {
        var result = new Dictionary<string, List<StateMachineDef>>();
        foreach (var (key, node) in (root["stateMachines"] as YMap)?.Entries ?? [])
        {
            var dot = key.Value.IndexOf('.');
            var moves = ((YMap)node).Entries
                .Select(e => new StateMoves(e.Key.Value, ((YSeq)e.Value).Items.Select(Text).ToArray()))
                .ToArray();
            var entity = key.Value[..dot];
            if (!result.TryGetValue(entity, out var list)) result[entity] = list = [];
            list.Add(new StateMachineDef(key.Value[(dot + 1)..], moves));
        }
        return result;
    }

    static CommandDef BuildCommand(string feature, string name, YMap c, YMap? permissions,
        IReadOnlyDictionary<string, EntityDef> entities, IReadOnlyDictionary<string, string> folders, StorageIndex? storage = null)
    {
        var entity = entities[Qualify(feature, Text(c["on"]))];
        var kind = OptionalText(c["kind"]) switch
        {
            null => CommandKind.Custom,
            "create" => CommandKind.Create,
            "update" => CommandKind.Update,
            "delete" => CommandKind.Delete,
            var k => throw new InvalidOperationException($"Unvalidated command kind '{k}'"),
        };
        TransitionDef? transition = null;
        if (c["transition"] is YMap t)
        {
            var field = OptionalText(c["field"])
                ?? (entity.StateMachines.Count == 1 ? entity.StateMachines[0].Field
                    : throw new InvalidOperationException($"Unvalidated transition field of command '{name}'"));
            string[] from = t["from"] is YSeq seq ? seq.Items.Select(Text).ToArray() : [Text(t["from"])];
            transition = new TransitionDef(field, from, Text(t["to"]));
        }
        var availableWhen = c["availableWhen"] is { } w ? Condition(entity, w, $"command '{name}' availableWhen", entities) : null;
        var collection = c["collection"] is YMap block ? CollectionAction(entity, block, c["input"] as YMap) : null;
        // A collection command's input is derived from the child (CollectionCommandRules): it carries the child fields'
        // labels, and the new-key input a label of the command's own (add-collection-commands D4).
        var child = collection is null ? null : ChildLocal(entity.Children.First(x => x.Name == collection.Collection).Entity);
        var input = ((c["input"] as YMap)?.Entries ?? [])
            .Select(e => child != null && e.Key.Value != collection!.NewKeyInput
                ? BuildField(entity.Feature, child, e.Key.Value, (YMap)e.Value, folders, commandInput: true, storage: storage)
                : BuildField(feature, name, e.Key.Value, (YMap)e.Value, folders, commandInput: true, storage: storage))
            .ToArray();
        var sets = ((c["sets"] as YMap)?.Entries ?? [])
            .Select(e => new SetDef(e.Key.Value, SetToken.TryParse(Text(e.Value))
                ?? throw new InvalidOperationException($"Unvalidated sets value '{Text(e.Value)}' in command '{name}'")))
            .ToArray();
        IReadOnlyList<string> roles = kind == CommandKind.Custom ? Roles(permissions?[name]) : [];
        var systemOnly = roles.Count == 1 && roles[0] == "System";
        if (systemOnly) roles = [];
        var rules = RuleNames(feature, c["rules"]);
        if (kind == CommandKind.Delete && rules.Count > 0)
            throw new InvalidOperationException($"Unvalidated rules on delete command '{name}'");
        var handler = OptionalText(c["handler"]) is { } h ? Qualify(feature, h) : null;
        IReadOnlyList<string> emits = c["emits"] switch
        {
            YScalar one => [Qualify(feature, one.Value)],
            YSeq many => many.Items.Select(i => Qualify(feature, Text(i))).ToArray(),
            null => [],
            _ => throw new InvalidOperationException($"Unvalidated emits of command '{name}'"),
        };
        return new CommandDef(name, feature, entity.QualifiedName, kind, transition, availableWhen, input, sets, roles, handler, emits, collection)
        {
            Rules = rules,
            SystemOnly = systemOnly,
            Idempotent = OptionalText(c["idempotent"]),
        };
    }

    /// <summary>The <c>collection</c> block of a command on <paramref name="root"/>. The fields it takes are the derived
    /// input between the key and the new-key input (CollectionCommandRules has checked the block and written that input).</summary>
    static CollectionActionDef CollectionAction(EntityDef root, YMap block, YMap? input)
    {
        var name = Text(block["name"]);
        var key = root.Children.First(x => x.Name == name).Key
            ?? throw new InvalidOperationException($"Unvalidated collection '{name}' without a key on '{root.Name}'");
        var action = Text(block["action"]) switch
        {
            "add" => Karu.Metamodel.CollectionAction.Add,
            "change" => Karu.Metamodel.CollectionAction.Change,
            "remove" => Karu.Metamodel.CollectionAction.Remove,
            var a => throw new InvalidOperationException($"Unvalidated collection action '{a}'"),
        };
        var newKey = action == Karu.Metamodel.CollectionAction.Change ? CollectionActionDef.NewKeyName(key) : null;
        var fields = (input?.Entries ?? []).Select(e => e.Key.Value).Where(n => n != key && n != newKey).ToArray();
        var merge = ((block["merge"] as YMap)?.Entries ?? []).Select(e => e.Key.Value).ToArray();
        return new CollectionActionDef(name, action, key, fields, merge);
    }

    // Approval references are semantically checked by ApprovalRules (group 3). Guards here reject
    // unvalidated input rather than silently manufacturing a partial graph.
    static IReadOnlyList<ApprovalDef> BuildApprovals(string feature, YMap root,
        IReadOnlyDictionary<string, EntityDef> entities, IReadOnlyList<ContractDef> contracts)
    {
        var approvals = new List<ApprovalDef>();
        foreach (var (key, node) in (root["approvals"] as YMap)?.Entries ?? [])
        {
            var approval = (YMap)node;
            var qualifiedEntity = Qualify(feature, Text(approval["on"]));
            if (!entities.TryGetValue(qualifiedEntity, out var entity) || entity.Feature != feature || entity.StateMachines.Count != 1)
                throw new InvalidOperationException($"Unvalidated approval '{key.Value}': requires an own-feature entity with one state machine");
            var trigger = Text(((YMap)approval["trigger"]!)["enters"]);
            var triggerField = entity.StateMachines[0].Field;
            if (!entity.Field(triggerField)!.EnumValues.Contains(trigger))
                throw new InvalidOperationException($"Unvalidated trigger '{trigger}' of approval '{key.Value}'");
            var steps = new List<ApprovalStepDef>();
            foreach (var item in ((YSeq)approval["steps"]!).Items)
            {
                var step = (YMap)item;
                var source = (YMap)step["approvers"]!;
                ApprovalApproverDef approver;
                if (source["role"] is YScalar role && source["resolver"] == null)
                    approver = new(ApprovalApproverKind.Role, role.Value);
                else if (source["resolver"] is YScalar resolver && source["role"] == null)
                {
                    var qualified = Qualify(feature, resolver.Value);
                    var contract = contracts.FirstOrDefault(c => c.QualifiedName == qualified);
                    if (contract is not { Kind: ContractKind.ApproverResolver } || contract.Input != entity.QualifiedName)
                        throw new InvalidOperationException($"Unvalidated resolver '{qualified}' of approval '{key.Value}'");
                    approver = new(ApprovalApproverKind.Resolver, qualified, contract);
                }
                else throw new InvalidOperationException($"Unvalidated approver source of approval '{key.Value}'");
                var rule = step["rule"] switch
                {
                    YScalar { Value: "any" } => ApprovalRuleDef.Any,
                    YScalar { Value: "all" } => ApprovalRuleDef.All,
                    YMap threshold when int.TryParse(OptionalText(threshold["atLeast"]), out var count) && count > 0
                        => ApprovalRuleDef.AtLeastCount(count),
                    _ => throw new InvalidOperationException($"Unvalidated rule of approval '{key.Value}'"),
                };
                var condition = step["when"] is { } when ? Condition(entity, when, $"approval '{key.Value}'", entities) : null;
                steps.Add(new ApprovalStepDef(Text(step["name"]), rule, approver, condition, Escalation(step["escalate"])));
            }
            approvals.Add(new ApprovalDef(key.Value, feature, entity.QualifiedName, triggerField, trigger, steps,
                Completion(approval["onApproved"]!), Completion(approval["onRejected"]!),
                OptionalText(approval["renamedFrom"]) is { } old ? Qualify(feature, old) : null));
        }
        return approvals;

        ApprovalCompletionDef Completion(YNode node)
        {
            if (node is YScalar command) return new(Qualify(feature, command.Value), []);
            var completion = (YMap)node;
            var bindings = new List<ApprovalInputBindingDef>();
            foreach (var (name, value) in (completion["input"] as YMap)?.Entries ?? [])
            {
                if (OptionalText(value) != "$comment") throw new InvalidOperationException("Unvalidated approval input binding");
                bindings.Add(new(name.Value, new(ApprovalInputSourceKind.Comment)));
            }
            return new(Qualify(feature, Text(completion["command"])), bindings);
        }
    }

    // ---- contracts, computed fields and rules (validated by ContractRules) ----

    static IReadOnlyList<string> RuleNames(string feature, YNode? n) => Roles(n).Select(r => Qualify(feature, r)).ToArray();

    /// <summary>The contract, or null for a row filter that declares no <c>entity</c> (no <see cref="ContractDef"/> can hold it;
    /// the contract rules report it).</summary>
    static ContractDef? BuildContract(string feature, string name, YMap c)
    {
        var kind = Text(c["kind"]) switch
        {
            "calculation" => ContractKind.Calculation,
            "rule" => ContractKind.Rule,
            "commandHandler" => ContractKind.CommandHandler,
            "eventHandler" => ContractKind.EventHandler,
            "approverResolver" => ContractKind.ApproverResolver,
            "rowFilter" => ContractKind.RowFilter,
            var k => throw new InvalidOperationException($"Unvalidated contract kind '{k}' of contract '{name}'"),
        };
        FieldType? output = c["output"] is { } o
            ? Rules.FieldRules.TypeOf(Text(o)) is { } t and not (FieldType.Enum or FieldType.Ref or FieldType.Id) ? t
                : throw new InvalidOperationException($"Unvalidated output '{Text(o)}' of contract '{name}'")
            : null;
        if (kind == ContractKind.RowFilter) output = null;   // a row filter has no output; the contract rules report one
        if ((kind == ContractKind.Calculation) != (output != null))
            throw new InvalidOperationException($"Unvalidated contract '{name}': only a calculation has an output, and it needs one");
        var inputText = OptionalText(c["input"]);
        var eventText = OptionalText(c["event"]);
        var (input, @event) = kind switch
        {
            ContractKind.Calculation or ContractKind.Rule or ContractKind.CommandHandler or ContractKind.ApproverResolver =>
                inputText != null && eventText == null ? (Qualify(feature, inputText), (string?)null)
                    : throw new InvalidOperationException($"Unvalidated contract '{name}': a {Text(c["kind"])} needs an input and has no event"),
            ContractKind.RowFilter =>
                OptionalText(c["entity"]) is { } entityText ? (Qualify(feature, entityText), (string?)null) : (null, null),
            ContractKind.EventHandler =>
                inputText == null && eventText != null ? ("", Qualify(feature, eventText))
                    : throw new InvalidOperationException($"Unvalidated contract '{name}': an event handler needs an event and has no input"),
            _ => throw new InvalidOperationException($"Unvalidated contract kind {kind} of contract '{name}'"),
        };
        if (input == null) return null;
        return new ContractDef(name, feature, kind, input, output, RuleNames(feature, c["reads"]), @event,
            kind == ContractKind.CommandHandler ? PortUses(feature, c["uses"]) : null,
            c["data"] is YMap data ? new HandlerDataDef(RuleNames(feature, data["queries"]), RuleNames(feature, data["creates"]), RuleNames(feature, data["commands"])) : null);
    }

    // ---- events and subscribers (validated by EventRules) ----

    /// <summary>An event with its fields in declaration order; <paramref name="e"/> is null for <c>Name:</c> with no
    /// body.</summary>
    static EventDef BuildEvent(string feature, string name, YMap? e)
    {
        var fields = ((e?["fields"] as YMap)?.Entries ?? [])
            .Select(f => new EventFieldDef(f.Key.Value, Rules.FieldRules.TypeOf(Text(f.Value)) is { } t
                and (FieldType.String or FieldType.Int or FieldType.Decimal or FieldType.Bool or FieldType.Date or FieldType.DateTime)
                ? t : throw new InvalidOperationException($"Unvalidated type '{Text(f.Value)}' of field '{f.Key.Value}' of event '{name}'")))
            .ToArray();
        return new EventDef(name, feature, fields);
    }

    static SubscriberDef BuildSubscriber(string feature, YMap s) =>
        new(Qualify(feature, Text(s["on"])), Qualify(feature, Text(s["handler"])), feature);

    /// <summary>Refuses unvalidated contract input that the rules should have caught: a contract input that is not an
    /// entity of its feature, a reads item that is not an entity, a computed field whose contract is not a calculation
    /// on its entity with the field's type, and a rules item that is not a rule on the entity.</summary>
    static void EnsureContractUses(AppModel model)
    {
        foreach (var c in model.Contracts)
        {
            if (c.HasInput && model.FindEntity(c.Input)?.Feature != c.Feature)
                throw new InvalidOperationException($"Unvalidated input '{c.Input}' of contract '{c.QualifiedName}'");
            foreach (var r in c.Reads.Where(r => model.FindEntity(r) == null))
                throw new InvalidOperationException($"Unvalidated reads item '{r}' of contract '{c.QualifiedName}'");
        }
        void EnsureRules(IReadOnlyList<string> rules, string entity, string owner)
        {
            foreach (var r in rules)
                if (model.FindContract(r) is not { Kind: ContractKind.Rule } rule || rule.Input != entity)
                    throw new InvalidOperationException($"Unvalidated rules item '{r}' of {owner}");
        }
        foreach (var e in model.Entities)
        {
            foreach (var f in e.DeclaredFields.Where(f => f.IsComputed))
                if (model.FindContract(f.Computed!) is not { Kind: ContractKind.Calculation } calc || calc.Input != e.QualifiedName
                    || calc.Output != f.Type)
                    throw new InvalidOperationException($"Unvalidated computed '{f.Computed}' of field '{f.Name}' of '{e.QualifiedName}'");
            EnsureRules(e.Rules, e.QualifiedName, $"entity '{e.QualifiedName}'");
        }
        foreach (var cmd in model.Commands)
            EnsureRules(cmd.Rules, cmd.Entity, $"command '{cmd.QualifiedName}'");
    }

    /// <summary>The entity with its fields' <c>requiredWhen</c>, <c>readonlyWhen</c> and <c>refWhen</c> resolved, or null
    /// when no field declares one. A condition that does not resolve (unknown path, bad value) is left out instead of
    /// throwing; the field-condition and snapshot rules report it. A <c>refWhen</c> is read on the reference's target.</summary>
    static EntityDef? WithFieldConditions(EntityDef entity, YMap? fields, IReadOnlyDictionary<string, EntityDef> entities)
    {
        if (fields == null || !fields.Entries.Any(e => e.Value is YMap m && (m["requiredWhen"] != null || m["readonlyWhen"] != null || m["refWhen"] != null)))
            return null;
        var declared = entity.DeclaredFields.Select(f =>
        {
            if ((fields[f.Name] as YMap) is not { } fm) return f;
            var required = fm["requiredWhen"] is { } rw
                ? TryCondition(entity, rw, $"field '{f.Name}' requiredWhen", entities) : null;
            var readOnly = fm["readonlyWhen"] is { } ro
                ? TryCondition(entity, ro, $"field '{f.Name}' readonlyWhen", entities) : null;
            var refWhen = fm["refWhen"] is { } rf && f.Target is { } target && entities.GetValueOrDefault(target.QualifiedName) is { } targetEntity
                ? TryCondition(targetEntity, rf, $"field '{f.Name}' refWhen", entities) : null;
            return required == null && readOnly == null && refWhen == null ? f
                : f with { RequiredWhen = required, ReadonlyWhen = readOnly, RefWhen = refWhen };
        }).ToArray();
        return WithDeclaredFields(entity, declared);
    }

    /// <summary><paramref name="entity"/> with other declared fields (same names and order), keeping everything else.</summary>
    static EntityDef WithDeclaredFields(EntityDef entity, IEnumerable<FieldDef> declared) =>
        new(entity.Feature, entity.Name, declared, entity.IsAggregate, entity.Children, entity.Owner, entity.OwnerField)
        {
            RenamedFrom = entity.RenamedFrom,
            StateMachines = entity.StateMachines,
            Rules = entity.Rules,
            Permissions = entity.Permissions,
            ReadonlyWhen = entity.ReadonlyWhen,
            RowFilter = entity.RowFilter,
            RowFilterWhere = entity.RowFilterWhere,
            Ownership = entity.Ownership,
        };

    /// <summary>Replaces every snapshot field (built as a typed, read-only field from its expanded YAML) with the field its
    /// source gives (add-reference-snapshot design D2): the source's type, constraints and enum labels, required when every
    /// step of the path is, and <see cref="FieldDef.Snapshot"/>. A snapshot of a snapshot is resolved after its source.
    /// The snapshot rules have checked every path and refused cycles.</summary>
    static void ResolveSnapshots(List<(LoadedFeature Feature, List<EntityDef> Entities)> built, Dictionary<string, EntityDef> byName)
    {
        var paths = new Dictionary<(string Entity, string Field), string>();
        foreach (var (f, entities) in built)
            foreach (var e in entities)
                foreach (var (key, node) in (((f.App!.Root as YMap)?["entities"] as YMap)?[e.Name] as YMap)?["fields"] is YMap fields ? fields.Entries : [])
                    if (node is YMap m && m["snapshot"] is YScalar path) paths[(e.QualifiedName, key.Value)] = path.Value;
        if (paths.Count == 0) return;
        var done = new Dictionary<(string, string), FieldDef>();
        FieldDef Resolve(string entityName, string fieldName)
        {
            if (done.TryGetValue((entityName, fieldName), out var ready)) return ready;
            var entity = byName[entityName];
            var path = paths[(entityName, fieldName)];
            var steps = FieldPaths.Steps(byName.GetValueOrDefault, entity, path);
            if (steps is not { Count: >= 2 } || steps[0].Type != FieldType.Ref)
                throw new InvalidOperationException($"Unvalidated snapshot '{path}' of field '{fieldName}' of '{entityName}'");
            var source = steps[^1];
            if (steps[^2] is { Type: FieldType.Ref, Target: { } owner } && paths.ContainsKey((owner.QualifiedName, source.Name)))
                source = Resolve(owner.QualifiedName, source.Name);
            var old = entity.Field(fieldName)!;
            var field = new FieldDef(fieldName, source.Type, old.Column, old.Label,
                required: steps.Take(steps.Count - 1).All(s => s.Required) && source.Required,
                min: source.Min, max: source.Max, enumValues: source.EnumValues, enumLabels: source.EnumLabels,
                precision: source.Precision, scale: source.Scale, readOnly: true, renamedFrom: old.RenamedFrom)
            { Snapshot = new SnapshotDef(path, steps[0].Name, source) };
            done[(entityName, fieldName)] = field;
            return field;
        }
        foreach (var key in paths.Keys) Resolve(key.Entity, key.Field);
        for (var i = 0; i < built.Count; i++)
        {
            var entities = built[i].Entities;
            for (var j = 0; j < entities.Count; j++)
            {
                var e = entities[j];
                if (!e.DeclaredFields.Any(f => done.ContainsKey((e.QualifiedName, f.Name)))) continue;
                entities[j] = WithDeclaredFields(e, e.DeclaredFields.Select(f => done.GetValueOrDefault((e.QualifiedName, f.Name)) ?? f));
                byName[e.QualifiedName] = entities[j];
            }
        }
    }

    /// <summary><see cref="Condition"/> for input the rules have not checked: null instead of an exception.</summary>
    static ConditionDef? TryCondition(EntityDef entity, YNode node, string ctx, IReadOnlyDictionary<string, EntityDef> entities)
    {
        try { return Rules.QueryRules.ReadCondition(node, p => Terminal(entity, p.Value, entities), ctx, null); }
        catch (Exception e) when (e is InvalidOperationException or KeyNotFoundException) { return null; }
    }

    /// <summary>A validated condition (readonlyWhen, availableWhen) on <paramref name="entity"/>'s field paths.</summary>
    static ConditionDef Condition(EntityDef entity, YNode node, string ctx, IReadOnlyDictionary<string, EntityDef> entities) =>
        Rules.QueryRules.ReadCondition(node, p => Terminal(entity, p.Value, entities), ctx, null)
            ?? throw new InvalidOperationException($"Unvalidated condition in {ctx}");

    static IReadOnlyList<string> Roles(YNode? n) => (n as YSeq)?.Items.Select(Text).ToArray() ?? [];

    /// <summary>Brand in feature catalogue → Catalogue.Brand; Customers.Customer stays as it is.</summary>
    static string Qualify(string feature, string reference) =>
        reference.Contains('.') ? reference : $"{Naming.PascalCase(feature)}.{reference}";

    static QueryDef BuildQuery(string feature, string name, YMap q, IReadOnlyDictionary<string, EntityDef> entities)
    {
        var from = Qualify(feature, Text(q["from"]));
        var root = entities[from];
        Rules.Terminal? Resolve(YScalar path) => Terminal(root, path.Value, entities);
        var parameters = BuildParams(feature, name, q["params"] as YMap, entities);
        var symbols = parameters.ToDictionary(p => p.Name,
            p => new Rules.ParamSymbol(p.Name, p.Field.Type == FieldType.Ref ? null : p.Field.Type, p.Field.Target?.QualifiedName, p.Required, null),
            StringComparer.Ordinal);

        var select = ((YSeq)q["select"]!).Items.Select(Text).ToArray();
        var where = q["where"] is { } w
            ? Rules.QueryRules.ReadCondition(w, Resolve, $"query '{name}'", null, param: symbols)
                ?? throw new InvalidOperationException($"Unvalidated where in query '{name}'")
            : null;
        var orderBy = new List<OrderDef>();
        foreach (var item in (q["orderBy"] as YSeq)?.Items ?? [])
        {
            var path = Text(Rules.QueryRules.OrderPath(item));
            var descending = item is YMap m && m["dir"] is YScalar { Value: "desc" };
            orderBy.Add(new OrderDef(path, descending));
        }
        return new QueryDef(name, feature, from, select, where, orderBy) { Params = parameters };
    }

    /// <summary>Follows a validated path (brand.name) through reference targets to its last field; a value field is
    /// followed by exactly one part (billing.city, customer.billing.city).</summary>
    static Rules.Terminal Terminal(EntityDef entity, string path, IReadOnlyDictionary<string, EntityDef> entities)
    {
        var segs = path.Split('.');
        for (var i = 0; ; i++)
        {
            var field = entity.Field(segs[i]) ?? throw new InvalidOperationException($"Unvalidated path '{path}'");
            if (field.Type == FieldType.Value)
            {
                var part = i == segs.Length - 2 ? field.Part(segs[i + 1]) : null;
                return part != null ? new Rules.Terminal(part.Type, part.EnumValues)
                    : throw new InvalidOperationException($"Unvalidated path '{path}': a value field is followed by one part");
            }
            if (i == segs.Length - 1) return new Rules.Terminal(field.Type, field.EnumValues, Target: field.Target?.QualifiedName, KeyType: field.KeyType);
            entity = entities[field.Target?.QualifiedName ?? throw new InvalidOperationException($"Unvalidated path '{path}'")];
        }
    }

    static string Text(YNode? n) => ((YScalar)n!).Value;

    static string? OptionalText(YNode? n) => (n as YScalar)?.Value;

    static bool Bool(YNode? n) => n is YScalar s && YamlTreeLoader.ScalarToJson(s).Value is true;

    static decimal? Number(YNode? n) =>
        n is YScalar s ? decimal.Parse(s.Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture) : null;
}
