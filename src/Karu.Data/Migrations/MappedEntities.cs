using System.Text.Json;
using Karu.Metamodel;

namespace Karu.Data.Migrations;

/// <summary>Mapped entities and the migration folder (add-storage-mapping design D14): a table Karu created stays managed.</summary>
public static class MappedEntities
{
    /// <summary>The mapped entities whose entity name or table is in <paramref name="snapshot"/>, in model order.</summary>
    public static IReadOnlyList<EntityDef> InSnapshot(ModelSnapshot snapshot, AppModel model)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(model);
        return [.. model.Entities.Where(e => e.IsMapped
            && snapshot.Tables.Any(t => t.Entity == e.QualifiedName || t.Table == e.Table))];
    }

    /// <summary>The refusal line of one entity.</summary>
    public static string Refusal(EntityDef entity) =>
        $"{entity.QualifiedName} is in migrations/{ModelSnapshot.FileName} and cannot become mapped; a table Karu created stays managed";

    /// <summary>
    /// One refusal line per mapped entity found in the snapshot file at <paramref name="snapshotPath"/>. A missing or
    /// unreadable snapshot gives none (the commands report that themselves).
    /// </summary>
    public static IReadOnlyList<string> Refusals(string snapshotPath, AppModel model)
    {
        if (!model.Entities.Any(e => e.IsMapped) || !File.Exists(snapshotPath)) return [];
        ModelSnapshot snapshot;
        try { snapshot = ModelSnapshot.Parse(File.ReadAllText(snapshotPath)); }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return [];
        }
        return [.. InSnapshot(snapshot, model).Select(Refusal)];
    }

    /// <summary>True when the model has entities and every one is mapped: it needs no migrations folder.</summary>
    public static bool OnlyMapped(AppModel model) =>
        model.Entities.Any(e => e.IsMapped) && !model.Entities.Any(e => !e.IsMapped);
}
