using System.Data.Common;
using Karu.Data.Dialect;
using Karu.Data.Schema;
using Karu.Metamodel;

namespace Karu.Data.Migrations;

/// <summary>
/// Builds the tables of mapped entities in a scenario database from their mapping (add-storage-mapping design D14).
/// The tables are for fixtures only: a real deployment already owns them.
/// </summary>
public static class MappedFixture
{
    /// <summary>
    /// The mapped entities in reference order: an entity comes after the mapped entities it references, otherwise in
    /// model order. Self references add no edge; entities on a reference cycle follow the rest in model order.
    /// </summary>
    public static IReadOnlyList<EntityDef> InReferenceOrder(AppModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        var mapped = model.Entities.Where(e => e.IsMapped).ToList();
        var deps = mapped.ToDictionary(e => e, e => e.Columns
            .Where(f => f.Type == FieldType.Ref && f.Target is not null)
            .Select(f => mapped.FirstOrDefault(m => m.QualifiedName == f.Target!.QualifiedName))
            .Where(m => m is not null && m != e).Select(m => m!).ToHashSet());
        var ordered = new List<EntityDef>();
        var done = new HashSet<EntityDef>();
        while (mapped.FirstOrDefault(e => !done.Contains(e) && deps[e].All(done.Contains)) is { } next)
        {
            ordered.Add(next);
            done.Add(next);
        }
        ordered.AddRange(mapped.Where(e => !done.Contains(e)));
        return ordered;
    }

    /// <summary>The CREATE statements of every mapped entity, in reference order, rendered by the provider's DDL.</summary>
    public static IReadOnlyList<string> Statements(AppModel model, IDialectProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        return [.. InReferenceOrder(model)
            .SelectMany(SchemaOperation.ForNewEntity)
            .Select(provider.Ddl.Render)];
    }

    /// <summary>Creates the mapped tables on <paramref name="connection"/> in one transaction; does nothing without mapped entities.</summary>
    public static void Create(AppModel model, IDialectProvider provider, DbConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var statements = Statements(model, provider);
        if (statements.Count == 0) return;
        using var transaction = connection.BeginTransaction();
        foreach (var sql in statements)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }
        transaction.Commit();
    }
}
