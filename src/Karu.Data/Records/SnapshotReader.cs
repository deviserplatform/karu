using System.Data.Common;
using Karu.Data.Dialect;
using Karu.Data.Query;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Data.Records;

/// <summary>
/// Reads the values snapshot fields copy (add-reference-snapshot D3): per reference field, one compiled select of
/// every snapshot path of that reference from the target records by id (<see cref="QueryResolver.Snapshots"/>), with
/// the joins that query paths use, through the query compiler.
/// </summary>
internal sealed class SnapshotReader(IDialectProvider dialect, AppModel model)
{
        /// <summary>The snapshot fields of <paramref name="entity"/> that copy through <paramref name="reference"/>, in field order.</summary>
    public static IReadOnlyList<FieldDef> Of(EntityDef entity, FieldDef reference) =>
        entity.Fields.Where(f => f.Snapshot?.Reference == reference.Name).ToList();

    /// <summary>True when <paramref name="entity"/> has a snapshot field.</summary>
    public static bool Has(EntityDef entity) => entity.Fields.Any(f => f.IsSnapshot);

    /// <summary>
    /// For each target id in <paramref name="ids"/>, the value of every snapshot field of <paramref name="entity"/> that
    /// copies through <paramref name="reference"/>, by snapshot field name (a value from a value-object part as the part
    /// holds it). Read in <paramref name="tx"/>; one statement for all ids. A missing target has no entry.
    /// </summary>
    public Dictionary<RecordKey, Dictionary<string, object?>> Read(DbConnection connection, DbTransaction tx, EntityDef entity,
        FieldDef reference, IReadOnlyCollection<RecordKey> ids)
    {
        var result = new Dictionary<RecordKey, Dictionary<string, object?>>();
        var snapshots = Of(entity, reference);
        if (snapshots.Count == 0 || ids.Count == 0) return result;
        var target = model.FindEntity(reference.Target!.QualifiedName)
            ?? throw new InvalidOperationException($"Unknown entity '{reference.Target.QualifiedName}'.");
        var paths = snapshots.Select(s => s.Snapshot!.TargetPath).Distinct(StringComparer.Ordinal).ToList();
        var compiled = dialect.QueryCompiler.Compile(QueryResolver.SnapshotsOfKeys(model, target, ids.Distinct().ToList(), paths, dialect.Values));
        foreach (var row in RecordReader.Query(connection, compiled.Data, tx))
        {
            var cells = compiled.Values(row).ToList();
            var id = KeyValues.KeyOf(target.Key, dialect.Values.FromDb(cells[0].Field.Field, cells[0].Stored)!);
            var byPath = cells.Skip(1).ToDictionary(c => c.Field.Path, c => dialect.Values.FromDb(c.Field.Field, c.Stored), StringComparer.Ordinal);
            result[id] = snapshots.ToDictionary(s => s.Name, s => byPath[s.Snapshot!.TargetPath], StringComparer.Ordinal);
        }
        return result;
    }

    /// <summary>As <see cref="Read(DbConnection, DbTransaction, EntityDef, FieldDef, IReadOnlyCollection{RecordKey})"/> for
    /// integer ids, keyed by id.</summary>
    public Dictionary<long, Dictionary<string, object?>> Read(DbConnection connection, DbTransaction tx, EntityDef entity,
        FieldDef reference, IReadOnlyCollection<long> ids) =>
        Read(connection, tx, entity, reference, ids.Select(RecordKey.Of).ToList())
            .ToDictionary(kv => kv.Key.AsInt64(), kv => kv.Value);
}
