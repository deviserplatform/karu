using Karu.Data.Dialect;
using Karu.Data.Schema;
using Karu.Metamodel;

namespace Karu.Data.Sqlite;

/// <summary>Renders schema operations; identifiers come from the metamodel (validated names) and are double-quoted.</summary>
public sealed class SqliteDdlGenerator(ITypeMapper types) : IDdlGenerator
{
    /// <summary>Prefix of the rebuilt table; <c>karu_</c> is reserved by Naming, so it cannot collide with a model table.</summary>
    public const string RebuildPrefix = "karu_new_";

    public string Render(SchemaOperation operation) => operation switch
    {
        CreateTable ct => RenderCreateTable(ct.Entity.Table, ct.Entity),
        CreateUniqueIndex ui =>
            $"CREATE UNIQUE INDEX {Q(ui.IndexName)} ON {Q(ui.Table)} ({Q(ui.Column)}) WHERE {Q(ui.LiveColumn)} IS NULL;",
        CreateIndex ix =>
            $"CREATE INDEX {Q(ix.IndexName)} ON {Q(ix.Table)} ({Q(ix.Column)});",
        AlterTable at => RenderAlterTable(at),
        _ => throw new NotSupportedException($"{operation.GetType().Name} is not supported yet"),
    };

    private string RenderCreateTable(string table, EntityDef entity)
    {
        if (entity.IsMapped) return RenderMappedCreateTable(entity);
        var columns = entity.Columns.Select(f => $"  {Q(f.Column)} {types.ColumnType(f)}").ToList();
        if (entity.Key.Parts.Count > 1)
            columns.Add($"  PRIMARY KEY ({string.Join(", ", entity.Key.Parts.Select(p => Q(p.Column)))})");
        return $"CREATE TABLE {Q(table)} (\n{string.Join(",\n", columns)}\n);";
    }

    /// <summary>A mapped table for scenario fixtures (add-storage-mapping D9, D14): the key is <c>INTEGER PRIMARY KEY</c>
    /// whatever its declared type (<c>TEXT NOT NULL PRIMARY KEY</c> for a uuid or string key), the soft-delete column is <c>INTEGER NOT NULL DEFAULT 0</c> (flag) or a nullable
    /// <c>TEXT</c> (timestamp), and there is no <c>deleted_at</c> and no index. SQLite has one schema, so none is written.</summary>
    private string RenderMappedCreateTable(EntityDef entity)
    {
        var columns = entity.Columns.Select(f => f.Type == FieldType.Id
            ? f.KeyType == KeyType.Int ? $"  {Q(f.Column)} INTEGER PRIMARY KEY"
                : $"  {Q(f.Column)} TEXT NOT NULL PRIMARY KEY" + (f.KeyType == KeyType.Uuid && entity.Storage.KeyGeneration == KeyGeneration.Default ? " DEFAULT " + SqliteTypeMapper.UuidDefault : "")
            : $"  {Q(f.Column)} {types.ColumnType(f)}").ToList();
        var soft = entity.SoftDelete;
        if (soft.Column is { } column && entity.Columns.All(f => f.Column != column))
            columns.Add(soft.Kind switch
            {
                SoftDeleteKind.Flag => $"  {Q(column)} INTEGER NOT NULL DEFAULT 0",
                SoftDeleteKind.Timestamp => $"  {Q(column)} TEXT",
                _ => throw new NotSupportedException($"soft delete {soft.Kind} has no mapped column"),
            });
        if (entity.Key.Parts.Count > 1)
            columns.Add($"  PRIMARY KEY ({string.Join(", ", entity.Key.Parts.Select(p => Q(p.Column)))})");
        return $"CREATE TABLE {Q(entity.Table)} (\n{string.Join(",\n", columns)}\n);";
    }

    /// <summary>add-alter-migrations D7: <c>-- &lt;Summary&gt;</c> on its own line, then a rebuild when a column definition
    /// changes, otherwise only the index statements, otherwise a comment that the SQLite storage does not change.
    /// Statements are separated by a blank line, as between the operations of a script.</summary>
    private string RenderAlterTable(AlterTable op)
    {
        var statements = NeedsRebuild(op) ? Rebuild(op) : IndexOnly(op);
        if (statements.Count == 0)
            statements = [$"-- SQLite storage does not change for {string.Join(", ", op.Columns.OfType<AlterColumn>().Select(c => c.Field.Name))}"];
        return $"-- {op.Summary}\n{string.Join("\n\n", statements)}";
    }

    /// <summary>Any added or dropped column, a renamed column, a changed column definition, or a Review conversion
    /// (a narrower decimal keeps <c>REAL</c>, but its values still go through the reviewer's expression).</summary>
    private bool NeedsRebuild(AlterTable op) => op.Columns.Any(c => c switch
    {
        AddColumn or DropColumn => true,
        AlterColumn a => a.IsRename || a.Conversion.Kind == ConversionKind.Review
            || types.ColumnType(a.Old) != types.ColumnType(a.Field),
        _ => throw new NotSupportedException(c.GetType().Name),
    });

    private List<string> IndexOnly(AlterTable op)
    {
        if (op.RenamedIndexes.Count > 0)
            throw new InvalidOperationException("Index renames follow a column rename, which rebuilds the table");
        return [.. op.DroppedIndexes.Select(n => $"DROP INDEX {Q(n)};"), .. op.CreatedIndexes.Select(Render)];
    }

    /// <summary>Create <c>karu_new_&lt;table&gt;</c> in field order, copy every row with its id, drop the old table,
    /// rename, recreate every index of the entity. No pragmas: the runner turns foreign keys off around the script and
    /// checks them before commit (D10).</summary>
    private List<string> Rebuild(AlterTable op)
    {
        var entity = op.Entity;
        var table = entity.Table;
        var temp = RebuildPrefix + table;
        var adds = op.Columns.OfType<AddColumn>().ToDictionary(a => a.Field.Column);
        var alters = op.Columns.OfType<AlterColumn>().ToDictionary(a => a.Field.Column);
        var expressions = entity.Columns.Select(f =>
            adds.TryGetValue(f.Column, out var add) ? SqliteConversions.Fill(entity, add)
            : alters.TryGetValue(f.Column, out var alter) ? SqliteConversions.Copy(entity, alter)
            : Q(f.Column));
        return
        [
            RenderCreateTable(temp, entity),
            $"INSERT INTO {Q(temp)} ({string.Join(", ", entity.Columns.Select(f => Q(f.Column)))}) " +
                $"SELECT {string.Join(", ", expressions)} FROM {Q(table)};",
            $"DROP TABLE {Q(table)};",
            $"ALTER TABLE {Q(temp)} RENAME TO {Q(table)};",
            .. SchemaOperation.Indexes(entity).Select(Render),
        ];
    }

    private static string Q(string identifier) => SqliteConversions.Quote(identifier);
}
