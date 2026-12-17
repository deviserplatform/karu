using Karu.Data.Dialect;
using Karu.Data.Schema;
using Karu.Metamodel;

namespace Karu.Data.SqlServer;

/// <summary>Renders schema operations (create only, design D5/D6); identifiers come from the metamodel (validated names) and are
/// double-quoted. Every statement ends with <c>;</c>; create-only scripts need no <c>GO</c>.</summary>
public sealed class SqlServerDdlGenerator(SqlServerTypeMapper types) : IDdlGenerator
{
    public string Render(SchemaOperation operation) => operation switch
    {
        CreateTable ct => RenderCreateTable(ct),
        CreateUniqueIndex ui =>
            $"CREATE UNIQUE INDEX {Q(ui.IndexName)} ON {Q(ui.Table)} ({Q(ui.Column)}) WHERE {Q(ui.LiveColumn)} IS NULL;",
        CreateIndex ix =>
            $"CREATE INDEX {Q(ix.IndexName)} ON {Q(ix.Table)} ({Q(ix.Column)});",
        AlterTable at => throw new NotSupportedException(
            $"sqlserver: changing an existing table ('{at.Entity.Table}') is not supported yet; it comes in a later Karu release. No script was written."),
        _ => throw new NotSupportedException($"{operation.GetType().Name} is not supported yet"),
    };

    private string RenderCreateTable(CreateTable op)
    {
        var entity = op.Entity;
        if (entity.IsMapped) return RenderMappedCreateTable(entity);
        var columns = entity.Columns.Select(f => $"  {Q(f.Column)} {types.ColumnDefinition(f, entity.Table)}").ToList();
        if (entity.Key.Parts.Count > 1)
            columns.Add($"  CONSTRAINT {Q("pk_" + entity.Table)} PRIMARY KEY ({string.Join(", ", entity.Key.Parts.Select(p => Q(p.Column)))})");
        return $"CREATE TABLE {Q(entity.Table)} (\n{string.Join(",\n", columns)}\n);";
    }

    /// <summary>Mapped entities come in a later Karu release (the model refuses them on SQL Server, KARU727).</summary>
    private static string RenderMappedCreateTable(EntityDef entity) =>
        throw new NotSupportedException($"mapped entity '{entity.QualifiedName}' cannot be created on sqlserver yet: mapped entities on SQL Server come in a later Karu release");

    private static string Q(string identifier) => SqlIdentifiers.Quote(identifier);
}
