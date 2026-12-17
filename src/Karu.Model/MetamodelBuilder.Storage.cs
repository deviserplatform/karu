using Karu.Metamodel;
using Karu.Model.Rules;
using Karu.Model.Yaml;

namespace Karu.Model;

public static partial class MetamodelBuilder
{
    /// <summary>A column entry of a storage file: a name, an optional physical type, and for a value-object field the
    /// entries of its parts.</summary>
    internal sealed record MappedColumn(string? Column, string? Type, IReadOnlyDictionary<string, MappedColumn>? Parts);

    /// <summary>What the storage file says about one mapped entity, read leniently: anything missing or malformed is null or
    /// empty, because the storage rules report it and the builder only runs on a model without errors.</summary>
    internal sealed record EntityStorageMap(
        EntityStorage Storage, string? Table, string? IdColumn, string? IdType, string? Owner,
        IReadOnlyDictionary<string, MappedColumn> Columns);

    /// <summary>The storage maps of every mapped entity by qualified name (<c>Sales.Order</c>).</summary>
    internal sealed class StorageIndex
    {
        public static StorageIndex Empty { get; } = new(new Dictionary<string, EntityStorageMap>());

        readonly IReadOnlyDictionary<string, EntityStorageMap> _maps;
        readonly IReadOnlyDictionary<string, KeyType> _keyTypes;
        readonly IReadOnlyDictionary<string, int> _keyMax;

        /// <param name="maps">The storage maps of the mapped entities by qualified name.</param>
        /// <param name="keyTypes">The key type of every entity that declares a non-integer <c>id:</c>, by qualified name.</param>
        /// <param name="keyMax">The declared <c>max</c> of every string <c>id:</c>, by qualified name.</param>
        public StorageIndex(IReadOnlyDictionary<string, EntityStorageMap> maps, IReadOnlyDictionary<string, KeyType>? keyTypes = null,
            IReadOnlyDictionary<string, int>? keyMax = null)
        {
            _maps = maps;
            _keyTypes = keyTypes ?? new Dictionary<string, KeyType>();
            _keyMax = keyMax ?? new Dictionary<string, int>();
        }

        /// <summary>The key type of an entity by qualified name: what its <c>id:</c> declares, integer without one.</summary>
        public KeyType KeyTypeOf(string qualified) => _keyTypes.GetValueOrDefault(qualified);

        /// <summary>The map of a mapped entity, or null for a managed one.</summary>
        public EntityStorageMap? For(string qualified) => _maps.GetValueOrDefault(qualified);

        /// <summary>The reference target for <paramref name="qualified"/>: the target's schema, table and key column when it is
        /// mapped, else the derived managed table and key <c>id</c>.</summary>
        public ReferenceTarget Target(string qualified, string managedTable)
        {
            var keyType = KeyTypeOf(qualified);
            int? keyMax = keyType == KeyType.String && _keyMax.TryGetValue(qualified, out var max) ? max : null;
            if (For(qualified) is not { } map) return new ReferenceTarget(qualified, managedTable, KeyType: keyType, KeyMaxLength: keyMax);
            return new ReferenceTarget(qualified, map.Table ?? managedTable, map.Storage.Schema, map.IdColumn ?? "id", Mapped: true, KeyType: keyType, KeyMaxLength: keyMax);
        }
    }

    /// <summary>Reads <c>infra/storage/*.yaml</c> into a lookup of the mapped entities. Never throws on bad input (design D5):
    /// a name that is not a valid mapped name is dropped, so the builder falls back to the derived one.</summary>
    internal static StorageIndex ReadStorage(LoadedModel loaded)
    {
        var maps = new Dictionary<string, EntityStorageMap>(StringComparer.Ordinal);
        var declared = KeyDeclarations(loaded);
        foreach (var file in loaded.Storage)
        {
            if (file.Root is not YMap root) continue;
            var feature = Path.GetFileNameWithoutExtension(file.Path);
            var known = loaded.Features.FirstOrDefault(f => f.Folder == feature);
            if (known == null) continue;
            var dialect = Scalar(root["dialect"]);
            if (root["entities"] is not YMap entities) continue;
            foreach (var (key, node) in entities.Entries)
                if (node is YMap entry && Scalar(entry["mode"]) == "mapped")
                    maps[Qualify(feature, key.Value)] = ReadEntity(entry, dialect, declared.GetValueOrDefault(Qualify(feature, key.Value)));
        }
        var keyTypes = declared.Where(d => d.Value.Type != KeyType.Int).ToDictionary(d => d.Key, d => d.Value.Type, StringComparer.Ordinal);
        var keyMax = declared.Where(d => d.Value is { Type: KeyType.String, Max: not null }).ToDictionary(d => d.Key, d => d.Value.Max!.Value, StringComparer.Ordinal);
        return maps.Count == 0 && keyTypes.Count == 0 ? StorageIndex.Empty : new StorageIndex(maps, keyTypes, keyMax);
    }

    static EntityStorageMap ReadEntity(YMap entry, string? dialect, KeyDeclaration? declared = null)
    {
        string? idColumn = null, idType = null;
        // generate absent: identity for an int id, default for a generated uuid id, none for an assigned id (add-record-keys D7).
        var generation = declared switch
        {
            { Assigned: true } => KeyGeneration.None,
            { Type: KeyType.Uuid } => KeyGeneration.Default,
            _ => KeyGeneration.Identity,
        };
        string? sequence = null;
        switch (entry["id"])
        {
            case YScalar s:
                idColumn = Name(s);
                break;
            case YMap id:
                idColumn = Name(id["column"]);
                idType = Scalar(id["type"]);
                switch (id["generate"])
                {
                    case YScalar g:
                        generation = Scalar(g) switch
                        {
                            "default" => KeyGeneration.Default,
                            "none" => KeyGeneration.None,
                            _ => KeyGeneration.Identity,
                        };
                        break;
                    case YMap g when Name(g["sequence"]) is { } seq:
                        generation = KeyGeneration.Sequence;
                        sequence = seq;
                        break;
                }
                break;
        }

        var soft = SoftDeleteDef.None;
        if (entry["softDelete"] is YMap sd && Name(sd["column"]) is { } softColumn)
            soft = new SoftDeleteDef(Scalar(sd["kind"]) == "flag" ? SoftDeleteKind.Flag : SoftDeleteKind.Timestamp, softColumn, Scalar(sd["type"]));
        var delete = soft.IsSoft ? DeleteMode.Soft : Scalar(entry["delete"]) == "hard" ? DeleteMode.Hard : DeleteMode.Disabled;

        var columns = new Dictionary<string, MappedColumn>(StringComparer.Ordinal);
        foreach (var (field, value) in (entry["columns"] as YMap)?.Entries ?? [])
            columns[field.Value] = ReadColumn(value);

        var owner = entry["owner"] is YScalar ownerColumn ? Name(ownerColumn) : null;
        var storage = new EntityStorage(StorageMode.Mapped, Name(entry["schema"]), generation, sequence, soft, delete,
            Bool(entry["readOnly"]), ((entry["ignore"] as YSeq)?.Items.OfType<YScalar>().Select(i => i.Value).ToArray() ?? []), dialect);
        return new EntityStorageMap(storage, Name(entry["table"]), idColumn, idType, owner, columns);
    }

    /// <summary>A plain column (<c>OrderDate</c>), a typed one (<c>{ column, type }</c>), or the part map of a value-object field.</summary>
    static MappedColumn ReadColumn(YNode node)
    {
        if (node is YScalar s) return new MappedColumn(Name(s), null, null);
        if (node is not YMap m) return new MappedColumn(null, null, null);
        if (m["column"] != null || m["type"] != null) return new MappedColumn(Name(m["column"]), Scalar(m["type"]), null);
        var parts = new Dictionary<string, MappedColumn>(StringComparer.Ordinal);
        foreach (var (part, value) in m.Entries) parts[part.Value] = ReadColumn(value);
        return new MappedColumn(null, null, parts);
    }

    /// <summary>The part columns of a value-object field of a mapped entity, by part name; parts with no valid column are left out.</summary>
    static IReadOnlyDictionary<string, (string Column, string? Type)> PartColumns(MappedColumn? field)
    {
        var parts = new Dictionary<string, (string, string?)>(StringComparer.Ordinal);
        foreach (var (part, column) in field?.Parts ?? new Dictionary<string, MappedColumn>())
            if (column.Column != null) parts[part] = (column.Column, column.Type);
        return parts;
    }

    /// <summary>A scalar's text, or null when the node is absent or not a scalar.</summary>
    static string? Scalar(YNode? n) => (n as YScalar)?.Value;

    /// <summary>A scalar that is a valid mapped name, or null.</summary>
    static string? Name(YNode? n) => Scalar(n) is { } v && Naming.IsMappedName(v) ? v : null;
}
