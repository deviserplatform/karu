using Karu.Metamodel;
using Karu.Model.Rules;
using Karu.Model.Yaml;

namespace Karu.Model;

public static partial class MetamodelBuilder
{
    /// <summary>The <c>id:</c> declaration of every entity that has a readable one, by qualified name (<c>Sales.Order</c>).</summary>
    internal static Dictionary<string, KeyDeclaration> KeyDeclarations(LoadedModel loaded)
    {
        var found = new Dictionary<string, KeyDeclaration>(StringComparer.Ordinal);
        foreach (var f in loaded.Features)
            foreach (var (key, node) in ((f.App?.Root as YMap)?["entities"] as YMap)?.Entries ?? [])
                if (KeyDeclaration.Read(node as YMap) is { } declaration)
                    found[Qualify(f.Folder, key.Value)] = declaration;
        return found;
    }

    /// <summary>The key of an entity from its <c>id:</c> (add-record-keys design D7), and for a mapped entity its id field.
    /// <list type="bullet">
    /// <item>No <c>id:</c>, or <c>id: int</c>: no key and, for a mapped entity, <see cref="FieldDef.ForMappedId"/> of the
    /// storage column: the entity builds exactly as before.</item>
    /// <item>A managed entity with another id: <see cref="FieldDef.ForDeclaredId"/> and a <see cref="KeySource.Declared"/>
    /// key whose generation is identity (int), default (uuid) or none (assigned).</item>
    /// <item>A mapped entity with another id: the key type goes on the storage column's field (<see cref="FieldDef.ForMappedId"/>,
    /// or <see cref="FieldDef.ForDeclaredId"/> with the storage column and physical type for an assigned or string id) and the
    /// generation is the storage file's <c>generate</c> (or its default).</item>
    /// </list></summary>
    static (KeyDef? Key, FieldDef? MappedId) BuildKey(KeyDeclaration? declaration, EntityStorageMap? map)
    {
        if (declaration == null || declaration.IsDefault)
            return (null, map == null ? null : FieldDef.ForMappedId(map.IdColumn ?? "id", map.IdType));
        var (type, assigned) = (declaration.Type, declaration.Assigned);
        if (map == null)
        {
            var field = FieldDef.ForDeclaredId(type, assigned, declaration.Max);
            var generation = assigned ? KeyGeneration.None : type == KeyType.Uuid ? KeyGeneration.Default : KeyGeneration.Identity;
            return (new KeyDef([field], KeySource.Declared, type, assigned, generation, declaration.Max), null);
        }
        var column = map.IdColumn ?? "id";
        var mappedField = assigned || declaration.Max != null
            ? FieldDef.ForDeclaredId(type, assigned, declaration.Max, column, map.IdType)
            : FieldDef.ForMappedId(column, map.IdType, type);
        return (new KeyDef([mappedField], KeySource.Declared, type, assigned, map.Storage.KeyGeneration, declaration.Max), mappedField);
    }

    /// <summary>The composite key of an entity from its <c>key: [a, b]</c> (add-composite-keys design D6): each named field of
    /// <paramref name="defs"/>, in key order, as <see cref="KeyDef.Composite"/>. Null when the entity declares no <c>key:</c>.
    /// <see cref="KeyRules"/> has refused every unsupported declaration; the guards here refuse only an unvalidated one.</summary>
    static KeyDef? BuildCompositeKey(YMap node, IReadOnlyList<FieldDef> defs)
    {
        if (node["key"] is not YSeq names) return null;
        var parts = names.Items.Select(item => defs.FirstOrDefault(f => f.Name == (item as YScalar)?.Value)
            ?? throw new InvalidOperationException($"Unvalidated composite key part '{(item as YScalar)?.Value}'")).ToArray();
        return KeyDef.Composite(parts);
    }
}
