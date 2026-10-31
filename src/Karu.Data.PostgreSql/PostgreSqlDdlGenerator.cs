using Karu.Data.Dialect;
using Karu.Data.Schema;

namespace Karu.Data.PostgreSql;

/// <summary>Renders schema operations; identifiers come from the metamodel (validated names) and are double-quoted.</summary>
public sealed class PostgreSqlDdlGenerator(ITypeMapper types) : IDdlGenerator
{
    public string Render(SchemaOperation operation) => operation switch
    {
        CreateTable ct => RenderCreateTable(ct),
        CreateUniqueIndex ui =>
            $"CREATE UNIQUE INDEX {Q(ui.IndexName)} ON {Q(ui.Table)} ({Q(ui.Column)}) WHERE {Q(ui.LiveColumn)} IS NULL;",
        CreateIndex ix =>
            $"CREATE INDEX {Q(ix.IndexName)} ON {Q(ix.Table)} ({Q(ix.Column)});",
        _ => throw new NotSupportedException($"{operation.GetType().Name} is not supported yet"),
    };

    private string RenderCreateTable(CreateTable op)
    {
        var columns = op.Entity.Fields.Select(f => $"  {Q(f.Column)} {types.ColumnType(f)}");
        return $"CREATE TABLE {Q(op.Entity.Table)} (\n{string.Join(",\n", columns)}\n);";
    }

    private static string Q(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";
}
