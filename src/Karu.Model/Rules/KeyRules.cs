using Karu.Metamodel;
using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

/// <summary>An entity's <c>id:</c> as written in the application file, read leniently: a value the schema refuses (an unknown
/// type, a <c>max</c> that is not a whole number) reads as absent, because the schema check reports it
/// (add-record-keys design D7). <c>id: int</c> and <c>id: uuid</c> are the short forms; <c>id: string</c> reads as a generated
/// string id without <c>max</c>, which <see cref="KeyRules"/> refuses.</summary>
/// <param name="Key">The <c>id</c> key node.</param>
/// <param name="Type">The key type.</param>
/// <param name="Assigned">True for <c>assigned: true</c>.</param>
/// <param name="Max">A string id's <c>max</c>, or null.</param>
/// <param name="AssignedKey">The <c>assigned</c> key node, or null when the form has none.</param>
/// <param name="MaxKey">The <c>max</c> key node, or null when the form has none.</param>
internal sealed record KeyDeclaration(YScalar Key, KeyType Type, bool Assigned, int? Max, YScalar? AssignedKey, YScalar? MaxKey)
{
    /// <summary>True when the id is exactly what an entity without <c>id:</c> has: an integer the database generates.</summary>
    public bool IsDefault => Type == KeyType.Int && !Assigned && MaxKey == null;

    /// <summary>The declaration of an entity body, or null when it declares none or the schema refuses it.</summary>
    public static KeyDeclaration? Read(YMap? entity)
    {
        if (entity?.KeyOf("id") is not { } key) return null;
        switch (entity["id"])
        {
            case YScalar s when TypeOf(s.Value) is { } type:
                return new KeyDeclaration(key, type, false, null, null, null);
            case YMap m when m["type"] is YScalar t && TypeOf(t.Value) is { } mapType:
            {
                var assigned = m["assigned"] is YScalar a && YamlTreeLoader.ScalarToJson(a).Value is true;
                int? max = m["max"] is YScalar mx && int.TryParse(mx.Value, out var n) && n >= 1 ? n : null;
                return new KeyDeclaration(key, mapType, assigned, max, m.KeyOf("assigned"), m.KeyOf("max"));
            }
            default:
                return null;
        }
    }

    /// <summary>The key type named by <c>int</c>, <c>uuid</c> or <c>string</c>, or null.</summary>
    public static KeyType? TypeOf(string text) => text switch
    {
        "int" => KeyType.Int,
        "uuid" => KeyType.Uuid,
        "string" => KeyType.String,
        _ => null,
    };

    /// <summary>The type as written in the model (<c>int</c>, <c>uuid</c>, <c>string</c>).</summary>
    public static string Name(KeyType type) => type switch
    {
        KeyType.Uuid => "uuid",
        KeyType.String => "string",
        _ => "int",
    };
}

/// <summary>The rules of <c>id:</c> that JSON Schema cannot express (add-record-keys design D7), all KARU341: a string id
/// declares <c>max</c> and is assigned, <c>max</c> belongs to a string id only, and a child entity has no assigned id. The
/// rules of <c>key:</c> (add-composite-keys design D6), all KARU342: the allowed part types, <c>id</c> and <c>key</c> not
/// together, no reference to, approval on or children of a composite-keyed entity. A feature whose application file has YAML
/// or schema errors is skipped.</summary>
static class KeyRules
{
    /// <summary>True when the entity declares <c>key:</c>, a composite key.</summary>
    public static bool IsComposite(EntitySymbol entity) => entity.Body?.KeyOf("key") != null;

    /// <summary>True when the child entity is composite-keyed and one part of its key is the reference to its root: that part
    /// is the owner, so the child has no separate owner column.</summary>
    public static bool OwnerIsKeyPart(EntitySymbol? child, ChildInfo owner) =>
        child?.Body is { } body && (body["key"] as YSeq)?.Items.OfType<YScalar>().Any(k => k.Value == AggregateRules.OwnerField(owner.Root)) == true
        && (child.Fields?[AggregateRules.OwnerField(owner.Root)] as YMap)?["ref"] is YScalar r && r.Value.Split('.')[^1] == owner.Root;

    /// <summary>KARU342 at <paramref name="at"/> when <paramref name="target"/> declares a composite key; true when it did.
    /// <paramref name="refusal"/> finishes the sentence "'Entity' has a composite key" (for example "and cannot be referenced").</summary>
    public static bool Refuse(EntitySymbol target, YNode at, string shown, string refusal, List<Diagnostic> diags)
    {
        if (!IsComposite(target)) return false;
        diags.Add(Diagnostic.Error(at, Codes.CompositeKeyDeclaration, $"'{shown}' has a composite key {refusal}"));
        return true;
    }

    /// <summary>The rules of one entity's <c>key:</c> list.</summary>
    static void CheckComposite(SymbolTable table, FeatureSymbols feature, EntitySymbol entity, List<Diagnostic> diags)
    {
        var body = entity.Body!;
        var keyNode = body.KeyOf("key")!;
        if (body.KeyOf("id") != null)
            diags.Add(Diagnostic.Error(keyNode, Codes.CompositeKeyDeclaration,
                $"entity '{entity.Name}' declares both id and key; an entity declares either id or key, not both"));
        if (body.KeyOf("children") is { } children)
            diags.Add(Diagnostic.Error(children, Codes.CompositeKeyDeclaration,
                $"'{entity.Name}' has a composite key; a composite-keyed entity cannot own children"));
        if (body["key"] is not YSeq parts) return;
        const string allowed = "a key part is an int, a string with max, a uuid, or a reference to an entity with a single-part key";
        foreach (var item in parts.Items.OfType<YScalar>())
        {
            if (entity.Fields?[item.Value] is not YMap field)
            {
                diags.Add(Diagnostic.Error(item, Codes.CompositeKeyDeclaration,
                    $"key part '{item.Value}' is not a field of '{entity.Name}'; {allowed}"));
                continue;
            }
            if (field["ref"] is YScalar) { }
            else if (field["value"] is YScalar)
                diags.Add(Diagnostic.Error(item, Codes.CompositeKeyDeclaration, $"key part '{item.Value}' is a value field; {allowed}"));
            else if (field["type"] is YScalar type)
            {
                if (type.Value is not ("int" or "string"))
                    diags.Add(Diagnostic.Error(item, Codes.CompositeKeyDeclaration,
                        $"key part '{item.Value}' has type {type.Value}; {allowed}"));
                else if (type.Value == "string" && field.KeyOf("max") == null)
                    diags.Add(Diagnostic.Error(item, Codes.CompositeKeyDeclaration,
                        $"key part '{item.Value}' is a string without max; a string key part needs max"));
            }
            else
                diags.Add(Diagnostic.Error(item, Codes.CompositeKeyDeclaration, $"key part '{item.Value}' is not a stored field; {allowed}"));
            if (field["computed"] != null || SnapshotRules.IsSnapshot(field))
                diags.Add(Diagnostic.Error(item, Codes.CompositeKeyDeclaration, $"key part '{item.Value}' is computed; a key part is a stored, given value"));
            if (!(field["required"] is YScalar required && YamlTreeLoader.ScalarToJson(required).Value is true))
                diags.Add(Diagnostic.Error(item, Codes.CompositeKeyDeclaration, $"key part '{item.Value}' must be required: true"));
        }
    }

    /// <summary>KARU728 for a composite key wider than the dialect's primary key limit. A part counts 4 bytes for an int, 16 for a
    /// uuid, two per character of a string's <c>max</c> and the target key's size for a reference (8 for an integer id, 16 for a
    /// uuid id, two per character of a string id's <c>max</c>). A part the other rules refuse adds nothing.</summary>
    static void CheckCompositeSize(SymbolTable table, FeatureSymbols feature, EntitySymbol entity, DialectLimits limit, List<Diagnostic> diags)
    {
        if (entity.Body!["key"] is not YSeq parts || limit.MaxPrimaryKeyBytes is not { } maxBytes) return;
        var total = 0L;
        foreach (var item in parts.Items.OfType<YScalar>())
        {
            if (entity.Fields?[item.Value] is not YMap field) continue;
            if (field["ref"] is YScalar r)
            {
                if (ReferenceRules.Resolve(table, feature, r, "ref", null) is { } target && !IsComposite(target))
                    total += KeyDeclaration.Read(target.Body) is { } id ? TypeBytes(id.Type, id.Max) : 8;
            }
            else if (field["type"] is YScalar { Value: "int" or "string" or "uuid" } type)
                total += TypeBytes(KeyDeclaration.TypeOf(type.Value)!.Value, field["max"] is YScalar m && int.TryParse(m.Value, out var n) ? n : null);
        }
        if (total > maxBytes)
            diags.Add(Diagnostic.Error(entity.Body.KeyOf("key")!, Codes.KeySizeAboveDialect,
                $"the key of '{entity.Name}' needs {total} bytes; {limit.Dialect} primary keys hold at most {maxBytes}"));
    }

    static int TypeBytes(KeyType type, int? max) => type switch
    {
        KeyType.Uuid => 16,
        KeyType.String => 2 * (max ?? 0),
        _ => 4,
    };

    public static void Check(LoadedModel model, IReadOnlyList<DialectLimits> limits, List<Diagnostic> diags)
    {
        var primaryKey = limits.Where(l => l.MaxPrimaryKeyBytes != null).OrderBy(l => l.MaxPrimaryKeyBytes).FirstOrDefault();
        var table = CommandRules.Symbols(model);
        for (var i = 0; i < model.Features.Count; i++)
        {
            var feature = table.Features[i];
            if (feature.Incomplete || CommandRules.HasStructuralErrors(model.Features[i].App!.Path, diags)) continue;
            foreach (var entity in feature.Entities.Values)
            {
                if (IsComposite(entity))
                {
                    CheckComposite(table, feature, entity, diags);
                    if (primaryKey != null) CheckCompositeSize(table, feature, entity, primaryKey, diags);
                }
                if (KeyDeclaration.Read(entity.Body) is not { } id) continue;
                if (id.Type == KeyType.String)
                {
                    if (id.MaxKey == null)
                        diags.Add(Diagnostic.Error(id.Key, Codes.IdDeclaration,
                            "A string id needs max, for example id: { type: string, assigned: true, max: 20 }."));
                    if (!id.Assigned)
                        diags.Add(Diagnostic.Error(id.AssignedKey ?? id.Key, Codes.IdDeclaration,
                            "A string id must be assigned: add assigned: true."));
                    if (primaryKey is { MaxPrimaryKeyBytes: { } pkBytes } && id.MaxKey != null && id.Max is { } idMax && idMax > pkBytes / 2)
                        diags.Add(Diagnostic.Error(id.MaxKey, Codes.KeySizeAboveDialect,
                            $"a string id needs max {pkBytes / 2} or less on {primaryKey.Dialect} (a primary key holds at most {pkBytes} bytes)"));
                }
                else if (id.MaxKey != null)
                    diags.Add(Diagnostic.Error(id.MaxKey, Codes.IdDeclaration, "max applies only to a string id."));
                if (id.Assigned && id.AssignedKey != null && feature.Children.ContainsKey(entity.Name))
                    diags.Add(Diagnostic.Error(id.AssignedKey, Codes.IdDeclaration, "Child entities cannot have assigned ids yet."));
            }
        }
    }
}
