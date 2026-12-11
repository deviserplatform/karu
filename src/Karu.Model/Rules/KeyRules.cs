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
/// declares <c>max</c> and is assigned, <c>max</c> belongs to a string id only, and a child entity has no assigned id. A
/// feature whose application file has YAML or schema errors is skipped.</summary>
static class KeyRules
{
    public static void Check(LoadedModel model, List<Diagnostic> diags)
    {
        var table = CommandRules.Symbols(model);
        for (var i = 0; i < model.Features.Count; i++)
        {
            var feature = table.Features[i];
            if (feature.Incomplete || CommandRules.HasStructuralErrors(model.Features[i].App!.Path, diags)) continue;
            foreach (var entity in feature.Entities.Values)
            {
                if (KeyDeclaration.Read(entity.Body) is not { } id) continue;
                if (id.Type == KeyType.String)
                {
                    if (id.MaxKey == null)
                        diags.Add(Diagnostic.Error(id.Key, Codes.IdDeclaration,
                            "A string id needs max, for example id: { type: string, assigned: true, max: 20 }."));
                    if (!id.Assigned)
                        diags.Add(Diagnostic.Error(id.AssignedKey ?? id.Key, Codes.IdDeclaration,
                            "A string id must be assigned: add assigned: true."));
                }
                else if (id.MaxKey != null)
                    diags.Add(Diagnostic.Error(id.MaxKey, Codes.IdDeclaration, "max applies only to a string id."));
                if (id.Assigned && id.AssignedKey != null && feature.Children.ContainsKey(entity.Name))
                    diags.Add(Diagnostic.Error(id.AssignedKey, Codes.IdDeclaration, "Child entities cannot have assigned ids yet."));
            }
        }
    }
}
