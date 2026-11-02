using Karu.Data.Dialect;
using Karu.Data.Migrations;
using Karu.Data.Schema;
using Karu.Metamodel;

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
        AlterTable at => RenderAlterTable(at),
        _ => throw new NotSupportedException($"{operation.GetType().Name} is not supported yet"),
    };

    private string RenderCreateTable(CreateTable op)
    {
        var columns = op.Entity.Columns.Select(f => $"  {Q(f.Column)} {types.ColumnType(f)}");
        return $"CREATE TABLE {Q(op.Entity.Table)} (\n{string.Join(",\n", columns)}\n);";
    }

    /// <summary>add-alter-migrations D8: the line <c>-- &lt;Summary&gt;</c>, then the statements in the order dropped
    /// indexes, dropped columns, renames (columns, indexes, foreign keys), altered columns, added columns, created
    /// indexes, separated by blank lines. Statement order does not depend on the order of <c>Columns</c>.</summary>
    private string RenderAlterTable(AlterTable op)
    {
        var entity = op.Entity;
        var t = Q(entity.Table);
        var alters = op.Columns.OfType<AlterColumn>().ToList();
        var statements = new List<string>();

        // 1. Dropped indexes.
        statements.AddRange(op.DroppedIndexes.Select(name => $"DROP INDEX {Q(name)};"));

        // 2. Dropped columns.
        statements.AddRange(op.Columns.OfType<DropColumn>().Select(d => $"ALTER TABLE {t} DROP COLUMN {Q(d.Old.Column)};"));

        // 3. Renames of kept columns (a review conversion replaces the column instead, step 4), then their indexes,
        // then their foreign keys, whose PostgreSQL default names <table>_<column>_fkey follow the column.
        var renames = alters.Where(a => a.IsRename && a.Conversion.Kind != ConversionKind.Review).ToList();
        statements.AddRange(renames.Select(a => $"ALTER TABLE {t} RENAME COLUMN {Q(a.Old.Column)} TO {Q(a.Field.Column)};"));
        statements.AddRange(op.RenamedIndexes.Select(r => $"ALTER INDEX {Q(r.From)} RENAME TO {Q(r.To)};"));
        statements.AddRange(renames.Where(a => a.Old.Type == FieldType.Ref && a.Field.Type == FieldType.Ref)
            .Select(a => RenameConstraint(entity.Table, a.Old.Column, a.Field.Column)));

        // 4. Altered columns.
        foreach (var a in alters) statements.AddRange(AlterStatements(entity, a));

        // 5. Added columns.
        foreach (var add in op.Columns.OfType<AddColumn>()) statements.AddRange(AddStatements(entity, add));

        // 6. Created indexes, rendered as for new tables.
        statements.AddRange(op.CreatedIndexes.Select(Render));

        return $"-- {op.Summary}" + (statements.Count == 0 ? "" : "\n" + string.Join("\n\n", statements));
    }

    private IEnumerable<string> AlterStatements(EntityDef entity, AlterColumn a)
    {
        var t = Q(entity.Table);
        if (a.Conversion.Kind == ConversionKind.Review)
        {
            // ALTER COLUMN ... USING cannot hold the subquery a reviewer usually writes: add, update, drop (, rename).
            var target = a.IsRename ? a.Field.Column : "karu_new_" + a.Field.Column;
            yield return $"ALTER TABLE {t} ADD COLUMN {Q(target)} {types.ColumnType(Optional(a.Field))};";
            yield return $"UPDATE {t} SET {Q(target)} = {Review(entity, a.Field, a.Conversion.Reason ?? "", Q(a.Old.Column))};";
            if (a.Field.Required) yield return $"ALTER TABLE {t} ALTER COLUMN {Q(target)} SET NOT NULL;";
            yield return $"ALTER TABLE {t} DROP COLUMN {Q(a.Old.Column)};";
            if (!a.IsRename)
            {
                yield return $"ALTER TABLE {t} RENAME COLUMN {Q(target)} TO {Q(a.Field.Column)};";
                if (a.Field.Type == FieldType.Ref) yield return RenameConstraint(entity.Table, target, a.Field.Column);
            }
            yield break;
        }

        var c = Q(a.Field.Column);
        if (a.Conversion.Kind == ConversionKind.Cast)
            yield return $"ALTER TABLE {t} ALTER COLUMN {c} TYPE {StorageType(a.Field)} USING {PostgreSqlConversions.Using(a.Old, a.Field, c)};";
        if (!a.Old.Required && a.Field.Required)
        {
            if (a.Conversion.FillNullsWith is { } v) yield return $"UPDATE {t} SET {c} = {Literal(v)} WHERE {c} IS NULL;";
            yield return $"ALTER TABLE {t} ALTER COLUMN {c} SET NOT NULL;";
        }
        else if (a.Old.Required && !a.Field.Required)
            yield return $"ALTER TABLE {t} ALTER COLUMN {c} DROP NOT NULL;";
    }

    private IEnumerable<string> AddStatements(EntityDef entity, AddColumn add)
    {
        var t = Q(entity.Table);
        var c = Q(add.Field.Column);
        // No NOT NULL ... DEFAULT: that would leave a database default the model does not have.
        yield return $"ALTER TABLE {t} ADD COLUMN {c} {types.ColumnType(Optional(add.Field))};";
        var fill = add.Fill switch
        {
            FillValue v => Literal(v.EnumValue),
            FillReview r => Review(entity, add.Field, r.Reason, null),
            _ => null,
        };
        if (fill is not null) yield return $"UPDATE {t} SET {c} = {fill};";
        if (add.Field.Required) yield return $"ALTER TABLE {t} ALTER COLUMN {c} SET NOT NULL;";
    }

    private static string RenameConstraint(string table, string fromColumn, string toColumn) =>
        $"ALTER TABLE {Q(table)} RENAME CONSTRAINT {Q($"{table}_{fromColumn}_fkey")} TO {Q($"{table}_{toColumn}_fkey")};";

    /// <summary><c>karu_review('&lt;Entity.field&gt;: &lt;reason&gt;'[, old column])</c> (D3).</summary>
    private static string Review(EntityDef entity, FieldDef field, string reason, string? oldColumn) =>
        $"{ReviewPlaceholder.Name}({Literal($"{entity.QualifiedName}.{field.Name}: {reason}")}"
        + (oldColumn is null ? "" : ", " + oldColumn) + ")";

    /// <summary>The column type for <c>ALTER COLUMN ... TYPE</c>: no NOT NULL and no REFERENCES.</summary>
    private string StorageType(FieldDef field) =>
        field.Type == FieldType.Ref ? "bigint" : types.ColumnType(Optional(field));

    /// <summary>The same field as optional, so the type mapper renders no NOT NULL (set by its own statement).</summary>
    private static FieldDef Optional(FieldDef f) => !f.Required ? f :
        new FieldDef(f.Name, f.Type, f.Column, f.Label, required: false, unique: f.Unique, min: f.Min, max: f.Max,
            enumValues: f.EnumValues, enumLabels: f.EnumLabels, precision: f.Precision, scale: f.Scale, readOnly: f.ReadOnly,
            target: f.Target, defaultValue: f.Default, renamedFrom: f.RenamedFrom);

    private static string Literal(string value) => "'" + value.Replace("'", "''") + "'";

    private static string Q(string identifier) => "\"" + identifier.Replace("\"", "\"\"") + "\"";
}
