using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

/// <summary>A child entity as declared: its root entity, its collection key and the node that names the child.</summary>
sealed record ChildInfo(string Root, string Collection, YScalar CollectionKey, YScalar At);

/// <summary>Aggregate and child-collection rules (add-children-and-value-objects design D4): children need
/// <c>aggregate: true</c>, a child is an own-feature entity in one collection, owns no children, declares no field named
/// like its owner field and no <c>readonlyWhen</c> (KARU317, KARU318); a collection's <c>readonlyWhen</c> is a condition
/// on its root (KARU320-323). Uses of a child on its own are reported where they are read (references here and in
/// <see cref="CommandRules"/>, commands' and approvals' <c>on</c>, permissions, state machines, UI files) through
/// <see cref="Misuse(EntitySymbol, YNode, string, List{Diagnostic})"/>. The metamodel builder relies on these rules.</summary>
static class AggregateRules
{
    /// <summary>The children declared in <paramref name="app"/> by child entity name, for valid declarations only (an
    /// entity of the own feature); the first collection naming a child owns it.</summary>
    public static Dictionary<string, ChildInfo> Collect(string qualifier, YMap? app)
    {
        var children = new Dictionary<string, ChildInfo>();
        var entities = app?["entities"] as YMap;
        foreach (var (root, node) in entities?.Entries ?? [])
            foreach (var (collection, childNode) in ((node as YMap)?["children"] as YMap)?.Entries ?? [])
                if (ChildName(childNode) is { } at && LocalName(at.Value, qualifier) is { } local && entities!.KeyOf(local) != null)
                    children.TryAdd(local, new ChildInfo(root.Value, collection.Value, collection, at));
        return children;
    }

    /// <summary>The scalar naming the child entity of a collection: <c>CustomerAddress</c> or <c>{ entity: ... }</c>.</summary>
    static YScalar? ChildName(YNode? node) => node as YScalar ?? (node as YMap)?["entity"] as YScalar;

    /// <summary>The entity name inside the feature <paramref name="qualifier"/>, or null for another feature's name.</summary>
    static string? LocalName(string text, string qualifier)
    {
        var dot = text.IndexOf('.');
        return dot < 0 ? text : text[..dot] == qualifier ? text[(dot + 1)..] : null;
    }

    /// <summary>The owner field of a child of <paramref name="root"/>: the root's name in camel case.</summary>
    public static string OwnerField(string root) => char.ToLowerInvariant(root[0]) + root[1..];

    /// <summary>KARU318 at <paramref name="at"/> when <paramref name="target"/> is a child entity; true when it was.</summary>
    public static bool Misuse(EntitySymbol target, YNode at, string shown, List<Diagnostic> diags) =>
        Misuse(target.Feature.Children, target.Name, at, shown, diags);

    public static bool Misuse(Dictionary<string, ChildInfo> children, string name, YNode at, string shown, List<Diagnostic> diags)
    {
        if (!children.TryGetValue(name, out var child)) return false;
        diags.Add(Diagnostic.Error(at, Codes.ChildEntityMisuse,
            $"'{shown}' is a child of {child.Root}; child entities are reached through their root '{child.Root}'"));
        return true;
    }

    public static void Check(SymbolTable table, List<Diagnostic> diags)
    {
        foreach (var f in table.Features)
        {
            if (f.App?["entities"] is not YMap entities) continue;
            var first = f.Children;
            foreach (var (name, node) in entities.Entries)
            {
                if (node is not YMap entity) continue;
                var isChild = first.TryGetValue(name.Value, out var owner);
                CheckChildren(table, f, name, entity, isChild, first, diags);
                if (isChild) CheckChild(name, entity, owner!, diags);
            }
        }
    }

    /// <summary>The <c>children</c> of one entity: needs aggregate, an own-feature entity per collection, one collection
    /// per child, a collection name that is not a field name of the root, and a collection <c>readonlyWhen</c> that
    /// resolves on the root.</summary>
    static void CheckChildren(SymbolTable table, FeatureSymbols f, YScalar name, YMap entity, bool isChild,
        Dictionary<string, ChildInfo> first, List<Diagnostic> diags)
    {
        if (entity.KeyOf("children") is not { } childrenKey) return;
        if (isChild)
            diags.Add(Diagnostic.Error(childrenKey, Codes.ChildCollectionInvalid, $"child entity '{name.Value}' cannot own children"));
        else if (!IsTrue(entity["aggregate"]))
            diags.Add(Diagnostic.Error(childrenKey, Codes.ChildCollectionInvalid,
                $"'{name.Value}' declares children and needs aggregate: true"));
        if (entity["children"] is not YMap collections) return;
        var fields = entity["fields"] as YMap;
        foreach (var (collection, childNode) in collections.Entries)
        {
            // The root's record JSON carries fields and collections under one set of keys.
            if (fields?.KeyOf(collection.Value) != null || collection.Value is "id" or "deletedAt")
                diags.Add(Diagnostic.Error(collection, Codes.ChildCollectionInvalid,
                    $"collection '{collection.Value}' of '{name.Value}' is named like its field '{collection.Value}'; give the collection another name"));
            if (ChildName(childNode) is { } at)
            {
                var local = LocalName(at.Value, f.Qualifier);
                if (local == null || !f.Entities.ContainsKey(local))
                    diags.Add(Diagnostic.Error(at, Codes.ChildCollectionInvalid,
                        $"child '{at.Value}' must be an entity of feature {f.Qualifier}"));
                else if (first.TryGetValue(local, out var owner) && owner.CollectionKey != collection)
                    diags.Add(Diagnostic.Error(at, Codes.ChildCollectionInvalid,
                        $"'{at.Value}' is already the child of {owner.Root}.{owner.Collection}"));
            }
            if (childNode is YMap m && m["readonlyWhen"] is { } when
                && f.Entities.TryGetValue(name.Value, out var root))
                CommandRules.CheckCondition(table, root, when, $"collection '{collection.Value}' of entity '{name.Value}' readonlyWhen", diags);
        }
    }

    /// <summary>What a child entity may not declare: its own aggregate flag, a field named like its owner field, its
    /// own <c>readonlyWhen</c>.</summary>
    static void CheckChild(YScalar name, YMap entity, ChildInfo owner, List<Diagnostic> diags)
    {
        if (entity.KeyOf("aggregate") is { } aggregate && entity.KeyOf("children") == null && IsTrue(entity["aggregate"]))
            diags.Add(Diagnostic.Error(aggregate, Codes.ChildCollectionInvalid, $"child entity '{name.Value}' cannot own children"));
        var ownerField = OwnerField(owner.Root);
        // A composite child may name the reference to its root as a key part: that part is the owner (add-composite-keys).
        var ownerIsKeyPart = (entity["key"] as YSeq)?.Items.OfType<YScalar>().Any(k => k.Value == ownerField) == true
            && ((entity["fields"] as YMap)?[ownerField] as YMap)?["ref"] is YScalar ownerRef && ownerRef.Value.Split('.')[^1] == owner.Root;
        if (!ownerIsKeyPart && (entity["fields"] as YMap)?.KeyOf(ownerField) is { } clash)
            diags.Add(Diagnostic.Error(clash, Codes.ChildCollectionInvalid,
                $"'{name.Value}' declares field '{ownerField}', which is its owner field"));
        if (entity.KeyOf("readonlyWhen") is { } readonlyWhen)
            diags.Add(Diagnostic.Error(readonlyWhen, Codes.ChildEntityMisuse,
                $"'{name.Value}' is a child of {owner.Root}; child entities are reached through their root '{owner.Root}'"));
    }

    static bool IsTrue(YNode? n) =>
        n is YScalar s && YamlTreeLoader.ScalarToJson(s) is { Type: Newtonsoft.Json.Linq.JTokenType.Boolean } j && (bool)j;
}
