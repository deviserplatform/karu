using Karu.Data.Dialect;
using Karu.Data.Migrations;
using Karu.Data.Schema;
using Karu.Metamodel;

namespace Karu.Data.SqlServer;

/// <summary>Renders schema operations; identifiers come from the metamodel (validated names) and are double-quoted. Every
/// statement ends with <c>;</c>. Create scripts need no <c>GO</c>; an altered table writes one batch per statement, each
/// followed by a <c>GO</c> line (add-sqlserver-migrations D2).</summary>
public sealed class SqlServerDdlGenerator(SqlServerTypeMapper types) : IDdlGenerator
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
        var entity = op.Entity;
        if (entity.IsMapped) return RenderMappedCreateTable(entity);
        var columns = entity.Columns.Select(f => $"  {Q(f.Column)} {types.ColumnDefinition(f, entity.Table)}").ToList();
        if (entity.Key.Parts.Count > 1)
            columns.Add($"  CONSTRAINT {Q("pk_" + entity.Table)} PRIMARY KEY ({string.Join(", ", entity.Key.Parts.Select(p => Q(p.Column)))})");
        return $"CREATE TABLE {Q(entity.Table)} (\n{string.Join(",\n", columns)}\n);";
    }

    /// <summary>A mapped table for scenario fixtures (add-sqlserver-existing-databases D8): <c>IF SCHEMA_ID(N'&lt;s&gt;') IS NULL
    /// EXEC(N'CREATE SCHEMA [&lt;s&gt;]');</c> first when a schema is set, the qualified table name, declared physical types as given, else
    /// the type mapper's type without <c>COLLATE</c> (ADR-0048), keys <c>IDENTITY(1,1)</c> or <c>DEFAULT NEWID()</c> and a primary
    /// key over every key part, a flag soft delete as <c>bit NOT NULL DEFAULT 0</c> and a timestamp soft delete as its declared type
    /// or a nullable <c>datetimeoffset(3)</c>. No <c>deleted_at</c> and no index. Karu's own tables are not rendered here.</summary>
    private string RenderMappedCreateTable(EntityDef entity)
    {
        var storage = entity.Storage;
        var statements = new List<string>();
        if (!string.IsNullOrEmpty(storage.Schema))
            statements.Add($"IF SCHEMA_ID(N'{storage.Schema.Replace("'", "''", StringComparison.Ordinal)}') IS NULL EXEC(N'CREATE SCHEMA {Bracket(storage.Schema).Replace("'", "''", StringComparison.Ordinal)}');");
        string? sequence = null;
        if (storage is { KeyGeneration: KeyGeneration.Sequence, Sequence: { Length: > 0 } sequenceName })
        {
            sequence = SqlIdentifiers.Table(storage.Schema, sequenceName, Bracket);
            statements.Add($"IF OBJECT_ID(N'{sequence.Replace("'", "''", StringComparison.Ordinal)}', N'SO') IS NULL CREATE SEQUENCE {sequence} AS bigint START WITH 1;");
        }

        var columns = entity.Columns.Select(f => f.Type != FieldType.Id ? $"  {Q(f.Column)} {MappedColumn(f)}"
            : f.KeyType != KeyType.Int
                ? $"  {Q(f.Column)} {Declared(f, SqlServerTypeMapper.ReferenceType(f.KeyType, null, collate: false))} PRIMARY KEY"
                    + (f.KeyType == KeyType.Uuid && storage.KeyGeneration == KeyGeneration.Default ? " DEFAULT NEWID()" : "")
                : storage.KeyGeneration switch
                {
                    KeyGeneration.Identity => $"  {Q(f.Column)} {Declared(f, "bigint")} IDENTITY(1,1) PRIMARY KEY",
                    KeyGeneration.Sequence when sequence is not null => $"  {Q(f.Column)} {Declared(f, "bigint")} PRIMARY KEY DEFAULT (NEXT VALUE FOR {sequence})",
                    _ => $"  {Q(f.Column)} {Declared(f, "bigint")} PRIMARY KEY",
                }).ToList();
        var soft = entity.SoftDelete;
        if (soft.Column is { } column && entity.Columns.All(f => f.Column != column))
            columns.Add(soft.Kind switch
            {
                SoftDeleteKind.Flag => $"  {Q(column)} {DeclaredSoft(soft, "bit")} NOT NULL DEFAULT 0",
                SoftDeleteKind.Timestamp => $"  {Q(column)} {DeclaredSoft(soft, "datetimeoffset(3)")} NULL",
                _ => throw new NotSupportedException($"soft delete {soft.Kind} has no mapped column"),
            });
        if (entity.Key.Parts.Count > 1)
            columns.Add($"  PRIMARY KEY ({string.Join(", ", entity.Key.Parts.Select(p => Q(p.Column)))})");
        statements.Add($"CREATE TABLE {SqlIdentifiers.Table(storage.Schema, entity.Table, Q)} (\n{string.Join(",\n", columns)}\n);");
        return string.Join("\n\n", statements);
    }

    /// <summary>The declared physical type of a mapped id column, else <paramref name="fallback"/>.</summary>
    private static string Declared(FieldDef field, string fallback) =>
        string.IsNullOrWhiteSpace(field.PhysicalType) ? fallback : field.PhysicalType.Trim();

    /// <summary>A mapped non-id column: the declared physical type as given, with its nullability and, for a reference, its foreign
    /// key; else the type mapper's definition without <c>COLLATE</c>.</summary>
    private string MappedColumn(FieldDef field)
    {
        if (string.IsNullOrWhiteSpace(field.PhysicalType)) return types.ColumnType(field, collate: false);
        var declared = field.PhysicalType.Trim() + (field.Required ? " NOT NULL" : "");
        return field.Type == FieldType.Ref ? $"{declared} REFERENCES {SqlServerTypeMapper.ForeignKeyTarget(field.Target!)}" : declared;
    }

    private static string DeclaredSoft(SoftDeleteDef soft, string fallback) =>
        string.IsNullOrWhiteSpace(soft.PhysicalType) ? fallback : soft.PhysicalType.Trim();

    private static string Bracket(string identifier) => "[" + identifier.Replace("]", "]]", StringComparison.Ordinal) + "]";

    /// <summary>add-sqlserver-migrations D2: the line <c>-- &lt;Summary&gt;</c>, then every statement followed by a <c>GO</c>
    /// line, separated by blank lines: dropped and held indexes, held foreign keys, dropped columns, renames, altered columns,
    /// added columns, foreign keys, created and recreated indexes. Statement order does not depend on the order of
    /// <c>Columns</c>, except among the held indexes and foreign keys and among the added columns, which follow it.</summary>
    private string RenderAlterTable(AlterTable op)
    {
        var entity = op.Entity;
        var table = entity.Table;
        var t = Q(table);
        var alters = op.Columns.OfType<AlterColumn>().ToList();
        var statements = new List<string>();

        // The old fields of the columns that change or go: their indexes and foreign keys cannot stay around the change.
        var held = new List<(FieldDef Old, AlterColumn? Alter)>();
        foreach (var change in op.Columns)
        {
            if (change is DropColumn d) held.Add((d.Old, null));
            else if (change is AlterColumn a && NeedsColumnStatement(a)) held.Add((a.Old, a));
        }
        var droppedNames = op.DroppedIndexes.ToHashSet(StringComparer.Ordinal);
        var createdNames = op.CreatedIndexes.Select(IndexNameOf).ToHashSet(StringComparer.Ordinal);
        var heldIndexes = new List<string>();
        var recreated = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (old, alter) in held)
        {
            if (old.Unique && old.Name != entity.Id.Name && !droppedNames.Contains(new CreateUniqueIndex(table, old.Column).IndexName))
            {
                heldIndexes.Add(new CreateUniqueIndex(table, old.Column).IndexName);
                if (alter is { Field.Unique: true }) recreated.Add(new CreateUniqueIndex(table, alter.Field.Column).IndexName);
            }
            if (old.Type == FieldType.Ref && !droppedNames.Contains(new CreateIndex(table, old.Column).IndexName))
            {
                heldIndexes.Add(new CreateIndex(table, old.Column).IndexName);
                if (alter is { Field.Type: FieldType.Ref }) recreated.Add(new CreateIndex(table, alter.Field.Column).IndexName);
            }
        }

        // 1. Dropped indexes, then the held ones.
        statements.AddRange(op.DroppedIndexes.Concat(heldIndexes).Select(name => $"DROP INDEX {Q(name)} ON {t};"));

        // 2. Held foreign keys.
        statements.AddRange(held.Where(h => h.Old.Type == FieldType.Ref)
            .Select(h => $"ALTER TABLE {t} DROP CONSTRAINT {Q(ForeignKeyName(table, h.Old.Column))};"));

        // 3. Dropped columns.
        statements.AddRange(op.Columns.OfType<DropColumn>().Select(d => $"ALTER TABLE {t} DROP COLUMN {Q(d.Old.Column)};"));

        // 4. Renames of kept columns that no replacement column carries, then their indexes and foreign keys unless held
        // (a held one is dropped and created again under its new name).
        var renames = alters.Where(a => a.IsRename && !Replaces(a)).ToList();
        statements.AddRange(renames.Select(a => $"EXEC sp_rename N'[{table}].[{a.Old.Column}]', N'{a.Field.Column}', N'COLUMN';"));
        var heldSet = heldIndexes.ToHashSet(StringComparer.Ordinal);
        statements.AddRange(op.RenamedIndexes.Where(r => !heldSet.Contains(r.From))
            .Select(r => $"EXEC sp_rename N'[{table}].[{r.From}]', N'{r.To}', N'INDEX';"));
        statements.AddRange(renames.Where(a => a.Old.Type == FieldType.Ref && a.Field.Type == FieldType.Ref && !NeedsColumnStatement(a))
            .Select(a => $"EXEC sp_rename N'[{ForeignKeyName(table, a.Old.Column)}]', N'{ForeignKeyName(table, a.Field.Column)}', N'OBJECT';"));

        // 5. Altered columns, then the text columns whose unique flip alone changes their type.
        foreach (var a in alters.Where(NeedsColumnStatement)) statements.AddRange(AlterStatements(entity, a));
        statements.AddRange(UniqueFlipsThatResize(op).Select(f =>
            $"ALTER TABLE {t} ALTER COLUMN {Q(f.Column)} {SqlServerTypeMapper.StorageType(f)} {Nullability(f.Required)};"));

        // 6. Added columns.
        foreach (var add in op.Columns.OfType<AddColumn>()) statements.AddRange(AddStatements(entity, add));

        // 7. Foreign keys of added reference columns and of altered ones, in field order, after every column is in place.
        var foreignKeys = op.Columns.OfType<AddColumn>().Select(a => a.Field)
            .Concat(alters.Where(NeedsColumnStatement).Select(a => a.Field))
            .Where(f => f.Type == FieldType.Ref).Select(f => f.Column).ToHashSet(StringComparer.Ordinal);
        statements.AddRange(entity.Columns.Where(f => f.Type == FieldType.Ref && foreignKeys.Contains(f.Column)).Select(f =>
            $"ALTER TABLE {t} ADD CONSTRAINT {Q(ForeignKeyName(table, f.Column))} FOREIGN KEY ({Q(f.Column)}) REFERENCES {SqlServerTypeMapper.ForeignKeyTarget(f.Target!)};"));

        // 8. Created indexes, then the held ones created again, in the order of a new table; rendered as for new tables.
        statements.AddRange(op.CreatedIndexes.Select(Render));
        statements.AddRange(SchemaOperation.Indexes(entity)
            .Where(i => recreated.Contains(IndexNameOf(i)) && !createdNames.Contains(IndexNameOf(i))).Select(Render));

        return $"-- {op.Summary}" + (statements.Count == 0 ? "" : "\n" + string.Join("\n\n", statements.Select(s => s + "\nGO")));
    }

    /// <summary>Whether SQL Server needs a column statement: a conversion, a change of <c>required</c>, or <c>string</c> and
    /// <c>enum</c> swapped (D4: the sizes differ, and an <c>nvarchar(max)</c> column cannot be indexed).</summary>
    private static bool NeedsColumnStatement(AlterColumn a) =>
        a.Conversion.Kind != ConversionKind.Same
        || a.Old.Required != a.Field.Required
        || (a.Old.Type, a.Field.Type) is (FieldType.String, FieldType.Enum) or (FieldType.Enum, FieldType.String);

    /// <summary>
    /// The kept text fields that gained or lost <c>unique</c> and whose SQL Server type differs between the two forms (no
    /// <c>max</c>: <c>nvarchar(max)</c> against <c>nvarchar(850)</c>), in field order. The diff records such a flip only as a
    /// created or dropped <c>ux_</c> index, but an <c>nvarchar(max)</c> column cannot be indexed (error 1919) and an
    /// <c>nvarchar(850)</c> one refuses longer values, so the column is restated (add-sqlserver-migrations D2, decided
    /// during apply). A field whose alter already restates it is left out.
    /// </summary>
    private static IEnumerable<FieldDef> UniqueFlipsThatResize(AlterTable op)
    {
        var table = op.Entity.Table;
        var restated = op.Columns.OfType<AlterColumn>().Where(NeedsColumnStatement).Select(a => a.Field.Column)
            .Concat(op.Columns.OfType<AddColumn>().Select(a => a.Field.Column)).ToHashSet(StringComparer.Ordinal);
        var oldColumn = op.Entity.Columns.ToDictionary(f => f.Column, f => f.Column, StringComparer.Ordinal);
        foreach (var a in op.Columns.OfType<AlterColumn>()) oldColumn[a.Field.Column] = a.Old.Column;
        var created = op.CreatedIndexes.OfType<CreateUniqueIndex>().Select(u => u.IndexName).ToHashSet(StringComparer.Ordinal);
        var dropped = op.DroppedIndexes.ToHashSet(StringComparer.Ordinal);
        return op.Entity.Columns.Where(f =>
            SqlServerTypeMapper.UniqueChangesType(f) && !restated.Contains(f.Column)
            && (f.Unique
                ? created.Contains(new CreateUniqueIndex(table, f.Column).IndexName)
                : dropped.Contains(new CreateUniqueIndex(table, oldColumn[f.Column]).IndexName)));
    }

    /// <summary>A review conversion and a conversion to text add a new column, fill it, drop the old one and rename (D3).</summary>
    private static bool Replaces(AlterColumn a) =>
        a.Conversion.Kind == ConversionKind.Review
        || (a.Conversion.Kind == ConversionKind.Cast && a.Field.Type == FieldType.String);

    private IEnumerable<string> AlterStatements(EntityDef entity, AlterColumn a)
    {
        var t = Q(entity.Table);
        if (Replaces(a))
        {
            var target = a.IsRename ? a.Field.Column : "karu_new_" + a.Field.Column;
            var value = a.Conversion.Kind == ConversionKind.Review
                ? Review(entity, a.Field, a.Conversion.Reason ?? "", Q(a.Old.Column))
                : SqlServerConversions.Expression(a.Old, a.Field, Q(a.Old.Column));
            yield return $"ALTER TABLE {t} ADD {Q(target)} {SqlServerTypeMapper.StorageType(a.Field)} NULL;";
            yield return $"UPDATE {t} SET {Q(target)} = {value};";
            if (a.Field.Required) yield return $"ALTER TABLE {t} ALTER COLUMN {Q(target)} {SqlServerTypeMapper.StorageType(a.Field)} NOT NULL;";
            yield return $"ALTER TABLE {t} DROP COLUMN {Q(a.Old.Column)};";
            if (!a.IsRename)
                yield return $"EXEC sp_rename N'[{entity.Table}].[{target}]', N'{a.Field.Column}', N'COLUMN';";
            yield break;
        }

        var c = Q(a.Field.Column);
        var type = SqlServerTypeMapper.StorageType(a.Field);
        var becomesRequired = !a.Old.Required && a.Field.Required;
        // A conversion to decimal is the ALTER COLUMN itself; it keeps NOT NULL only when the field was and stays required.
        var keepsRequired = a.Old.Required && a.Field.Required;
        if (a.Conversion.Kind == ConversionKind.Cast)
            yield return $"ALTER TABLE {t} ALTER COLUMN {c} {type} {Nullability(keepsRequired)};";
        if (becomesRequired)
        {
            if (a.Conversion.FillNullsWith is { } v) yield return $"UPDATE {t} SET {c} = {Literal(v)} WHERE {c} IS NULL;";
            yield return $"ALTER TABLE {t} ALTER COLUMN {c} {type} NOT NULL;";
        }
        else if (a.Conversion.Kind != ConversionKind.Cast)
            yield return $"ALTER TABLE {t} ALTER COLUMN {c} {type} {Nullability(a.Field.Required)};";
    }

    private static IEnumerable<string> AddStatements(EntityDef entity, AddColumn add)
    {
        var t = Q(entity.Table);
        var c = Q(add.Field.Column);
        var type = SqlServerTypeMapper.StorageType(add.Field);
        // No NOT NULL ... DEFAULT: that would leave a database default the model does not have.
        yield return $"ALTER TABLE {t} ADD {c} {type} NULL;";
        var fill = add.Fill switch
        {
            FillValue v => Literal(v.EnumValue),
            FillReview r => Review(entity, add.Field, r.Reason, null),
            _ => null,
        };
        if (fill is not null) yield return $"UPDATE {t} SET {c} = {fill};";
        if (add.Field.Required) yield return $"ALTER TABLE {t} ALTER COLUMN {c} {type} NOT NULL;";
    }

    private static string Nullability(bool required) => required ? "NOT NULL" : "NULL";

    private static string ForeignKeyName(string table, string column) => $"fk_{table}_{column}";

    private static string IndexNameOf(SchemaOperation index) => index switch
    {
        CreateUniqueIndex u => u.IndexName,
        CreateIndex i => i.IndexName,
        _ => throw new NotSupportedException($"{index.GetType().Name} is not an index"),
    };

    /// <summary><c>karu_review(N'&lt;Entity.field&gt;: &lt;reason&gt;'[, old column])</c> (add-alter-migrations D3).</summary>
    private static string Review(EntityDef entity, FieldDef field, string reason, string? oldColumn) =>
        $"{ReviewPlaceholder.Name}({Literal($"{entity.QualifiedName}.{field.Name}: {reason}")}"
        + (oldColumn is null ? "" : ", " + oldColumn) + ")";

    /// <summary>A Unicode string literal; a quote is doubled.</summary>
    private static string Literal(string value) => "N'" + value.Replace("'", "''") + "'";

    private static string Q(string identifier) => SqlIdentifiers.Quote(identifier);
}
