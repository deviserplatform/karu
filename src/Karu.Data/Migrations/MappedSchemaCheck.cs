using System.Data.Common;
using System.Globalization;
using System.Text.RegularExpressions;
using Karu.Data.Dialect;
using Karu.Data.Schema;
using Karu.Metamodel;

namespace Karu.Data.Migrations;

/// <summary>How serious a <see cref="MappedSchemaFinding"/> is: an error stops startup, a warning and a note are logged.</summary>
public enum MappedSchemaSeverity { Error, Warning, Note }

/// <summary>One difference between a mapped entity and the live database (add-storage-mapping design D13).</summary>
/// <param name="Severity">Error, warning or note.</param>
/// <param name="Entity">The qualified entity name, e.g. <c>Sales.Order</c>.</param>
/// <param name="Table">The mapped table or view name.</param>
/// <param name="Column">The column the finding is about; null for a finding about the table.</param>
/// <param name="Message">What differs, in a sentence that names the entity, table and column.</param>
public sealed record MappedSchemaFinding(MappedSchemaSeverity Severity, string Entity, string Table, string? Column, string Message)
{
    /// <summary>One line, <c>error Sales.Order Orders.ShipCity: message</c>; never holds a connection string.</summary>
    public override string ToString() =>
        $"{Severity.ToString().ToLowerInvariant()} {Entity} {Table}{(Column == null ? "" : "." + Column)}: {Message}";
}

/// <summary>
/// Compares every mapped entity of a model with the schema read from the data source (design D13). Reads through the
/// provider's schema introspector only and never writes. A model without mapped entities reads nothing and reports nothing.
/// </summary>
public static class MappedSchemaCheck
{
    /// <summary>Checks the mapped entities of <paramref name="model"/> against the database behind <paramref name="connection"/>.</summary>
    /// <param name="dialect">The data source's dialect name (<c>sqlite</c>, <c>postgresql</c> or <c>sqlserver</c>): selects the type rules and the
    /// physical types that are compared.</param>
    /// <param name="transaction">The transaction the connection is in, if any (a read-only session has one).</param>
    /// <returns>The findings in entity order; errors, warnings and notes.</returns>
    public static IReadOnlyList<MappedSchemaFinding> Check(AppModel model, IDialectProvider provider, DbConnection connection,
        string dialect, DbTransaction? transaction = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(dialect);
        var mapped = model.Entities.Where(e => e.IsMapped).ToList();
        var findings = new List<MappedSchemaFinding>();
        if (mapped.Count == 0) return findings;

        var kind = SchemaDialect.For(dialect);
        var names = kind.Names;

        // One read per distinct schema (null: the connection's current schema).
        var tables = new Dictionary<EntityDef, SchemaTable?>();
        var sequences = new List<SchemaSequence>();
        foreach (var group in mapped.GroupBy(e => kind.HasSchemas ? e.Schema : null))
        {
            var filter = new SchemaFilter(group.Key == null ? null : [group.Key], group.Select(e => e.Table).Distinct().ToList());
            var schema = provider.Introspector.Read(connection, filter, transaction);
            sequences.AddRange(schema.Sequences);
            foreach (var entity in group)
                tables[entity] = schema.Tables.FirstOrDefault(t => names.Equals(t.Name, entity.Table));
        }

        foreach (var entity in mapped)
            new EntityCheck(entity, tables[entity], sequences, kind, dialect, findings).Run();
        return findings;
    }

    private sealed class EntityCheck(EntityDef entity, SchemaTable? table, IReadOnlyList<SchemaSequence> sequences, SchemaDialect kind,
        string dialect, List<MappedSchemaFinding> findings)
    {
        private StringComparer names => kind.Names;
        private SchemaTable Table => table!;

        private void Add(MappedSchemaSeverity severity, string? column, string message) =>
            findings.Add(new MappedSchemaFinding(severity, entity.QualifiedName, entity.Table, column, message));

        private void Error(string? column, string message) => Add(MappedSchemaSeverity.Error, column, message);
        private void Warning(string? column, string message) => Add(MappedSchemaSeverity.Warning, column, message);
        private void Note(string? column, string message) => Add(MappedSchemaSeverity.Note, column, message);

        private SchemaColumn? Column(string name) => Table.Columns.FirstOrDefault(c => names.Equals(c.Name, name));

        private bool Declared(string? physicalType) =>
            physicalType != null && string.Equals(entity.Storage.Dialect, dialect, StringComparison.OrdinalIgnoreCase);

        public void Run()
        {
            var shown = SqlIdentifiers.Table(entity.Schema, entity.Table);
            if (table == null)
            {
                Error(null, $"{entity.QualifiedName}: the table or view {shown} does not exist in the database");
                return;
            }
            var writable = !entity.ReadOnly;
            if (writable && Table.IsView)
                Warning(null, $"{entity.QualifiedName} is writable but {entity.Table} is a view; mark it readOnly");

            var mappedColumns = new HashSet<string>(names);
            foreach (var field in entity.Columns)
            {
                mappedColumns.Add(field.Column);
                CheckField(field, writable);
            }
            CheckSoftDelete(mappedColumns);
            foreach (var ignored in entity.Storage.Ignore) mappedColumns.Add(ignored);

            CheckKey(writable);
            foreach (var field in entity.Fields.Where(f => f.Type == FieldType.Ref)) CheckReference(field);
            CheckUnmapped(mappedColumns, writable);
        }

        private void CheckField(FieldDef field, bool writable)
        {
            var column = Column(field.Column);
            if (column == null)
            {
                Error(field.Column, $"{entity.QualifiedName}: column {field.Column} of {entity.Table} (field {field.Name}) does not exist");
                return;
            }
            var keyType = field.Type == FieldType.Ref ? field.Target!.KeyType : field.KeyType;
            CheckType(field.Name, field.Type, column, field.PhysicalType, keyType: keyType);
            if (writable) CheckGenerated(column);
            if (field.Type == FieldType.Id && entity.Key is { Type: KeyType.String, MaxLength: { } keyMax } && column.Length is { } keyLength && keyLength < keyMax)
                Error(column.Name, $"{entity.QualifiedName}: key column {column.Name} of {entity.Table} holds at most {keyLength} characters but the key allows {keyMax}");
            if (field is { Type: FieldType.String, Max: { } max } && column.Length is { } length && length < max)
                Warning(column.Name, $"{entity.QualifiedName}: field {field.Name} allows {max:0} characters but column {column.Name} of {entity.Table} holds {length}; values longer than {length} characters cannot be stored");
            if (field.Type == FieldType.Decimal && column.Precision is { } precision && column.Family == TypeFamily.Decimal
                && (precision - (column.Scale ?? 0) < field.Precision - field.Scale || (column.Scale ?? 0) < field.Scale))
                Warning(column.Name, $"{entity.QualifiedName}: field {field.Name} is decimal({field.Precision},{field.Scale}) but column {column.Name} of {entity.Table} is {column.NativeType}; larger values cannot be stored");

            if (field.Type == FieldType.Id || field.IsComputed || table!.IsView || !writable || column.IsGenerated) return;
            if (!field.Required && !column.Nullable && column.Default == null && !column.IsIdentity)
                Error(column.Name, $"{entity.QualifiedName}: field {field.Name} is optional but column {column.Name} of {entity.Table} is NOT NULL without a default, so a create without it would fail");
            else if (field.Required && column.Nullable)
                Warning(column.Name, $"{entity.QualifiedName}: field {field.Name} is required but column {column.Name} of {entity.Table} accepts NULL");
        }

        /// <summary>A column the database generates (a SQL Server rowversion or computed column) cannot be written; reported once per column.</summary>
        private void CheckGenerated(SchemaColumn column)
        {
            if (!column.IsGenerated || !generated.Add(column.Name)) return;
            Error(column.Name, $"{entity.QualifiedName}: {column.Name} of {entity.Table} is generated by the database and cannot be written; map it on a `readOnly` entity or list it in `ignore`");
        }

        private readonly HashSet<string> generated = new(kind.Names);

        /// <summary>The type family, the declared physical type and the no-time-zone rule of one column.</summary>
        private void CheckType(string what, FieldType type, SchemaColumn column, string? physicalType, string? kindName = null, KeyType keyType = KeyType.Int)
        {
            if (!FamilyFits(type, column.Family, keyType))
            {
                if (keyType != KeyType.Int)
                {
                    var need = KeyColumn(keyType);
                    Error(column.Name, type == FieldType.Ref
                        ? $"{entity.QualifiedName}: reference {what} targets a {Lower(keyType)} key and needs a {need} column but column {column.Name} of {entity.Table} is {Lower(column.Family)}"
                        : $"{entity.QualifiedName}: a {Lower(keyType)} key needs a {need} column but column {column.Name} of {entity.Table} is {Lower(column.Family)}");
                    return;
                }
                var role = kindName ?? $"field {what}";
                var expected = type == FieldType.Bool && kindName != null ? "boolean" : Lower(type);
                Error(column.Name, kindName != null
                    ? $"{entity.QualifiedName}: a {kindName} column must be {expected} but column {column.Name} of {entity.Table} is {Lower(column.Family)}"
                    : $"{entity.QualifiedName}: the column {column.Name} of {entity.Table} is {Lower(column.Family)} and {role} is {expected}");
                return;
            }
            if (Declared(physicalType) && !NativeTypesMatch(kind, physicalType!, column.NativeType))
            {
                Error(column.Name, $"{entity.QualifiedName}: the declared type of {column.Name} is {physicalType} but the column of {entity.Table} is {column.NativeType}");
                return;
            }
            if (type == FieldType.DateTime && column.Family == TypeFamily.DateTime && NoZone(column.NativeType) is { } zone
                && !(Declared(physicalType) && BaseType(physicalType!) == BaseType(column.NativeType)))
            {
                // A multi-word catalogue name (timestamp without time zone) is shown as such, without its precision.
                var shown = zone.Native.Contains(' ', StringComparison.Ordinal) ? zone.Native : column.NativeType;
                Error(column.Name, $"{entity.QualifiedName}: {column.Name} of {entity.Table} is {shown} and has no time zone; the mapping must declare `type: {zone.Declare}` in a storage file with `dialect: {kind.Name}`");
            }
        }

        private (string Native, string Declare)? NoZone(string nativeType)
        {
            var bare = BaseType(nativeType);
            foreach (var (native, declare) in kind.NoZoneTypes)
                if (native.Replace(" ", "", StringComparison.Ordinal) == bare) return (native, declare);
            return null;
        }

        private void CheckSoftDelete(HashSet<string> mappedColumns)
        {
            var soft = entity.SoftDelete;
            if (soft.Kind is not (SoftDeleteKind.Timestamp or SoftDeleteKind.Flag) || soft.Column == null) return;
            mappedColumns.Add(soft.Column);
            var column = Column(soft.Column);
            if (column == null)
            {
                Error(soft.Column, $"{entity.QualifiedName}: soft-delete column {soft.Column} of {entity.Table} does not exist");
                return;
            }
            if (!entity.ReadOnly) CheckGenerated(column);
            if (soft.Kind == SoftDeleteKind.Flag)
                CheckType("", FieldType.Bool, column, soft.PhysicalType, "flag");
            else
                CheckType("", FieldType.DateTime, column, soft.PhysicalType, "timestamp");
        }

        /// <summary>The key columns of a composite key, in key order, against the table's primary key or a unique index that
        /// covers exactly those columns in that order (add-composite-keys design D6).</summary>
        private void CheckCompositeKey()
        {
            var columns = entity.Key.Parts.Select(p => p.Column).ToArray();
            if (Table.IsView || columns.Any(c => Column(c) == null)) return;   // a missing column is reported by its field

            bool SameOrder(IReadOnlyList<string> other) => other.Count == columns.Length && columns.Zip(other).All(p => names.Equals(p.First, p.Second));
            bool SameSet(IReadOnlyList<string> other) => other.Count == columns.Length && columns.All(c => other.Any(o => names.Equals(o, c)));
            static string List(IEnumerable<string> list) => "(" + string.Join(", ", list) + ")";

            var expected = List(columns);
            var primary = SameOrder(Table.PrimaryKey);
            var unique = Table.Indexes.Any(i => i.Unique && i.Predicate == null && SameOrder(i.Columns));
            if (primary) return;
            if (unique)
            {
                if (Table.PrimaryKey.Count == 0)
                    Warning(columns[0], $"{entity.QualifiedName}: {entity.Table} has no primary key; key columns {expected} are covered by a unique index only");
                return;
            }
            var actual = Table.PrimaryKey.Count > 0 ? $"the primary key is {List(Table.PrimaryKey)}"
                : Table.Indexes.Where(i => i.Unique && i.Predicate == null).Select(i => List(i.Columns)).ToArray() is { Length: > 0 } uniques
                    ? $"the table has no primary key and its unique indexes are {string.Join(", ", uniques)}"
                    : "the table has no primary key and no unique index";
            var order = Table.PrimaryKey.Count > 0 && SameSet(Table.PrimaryKey) || Table.Indexes.Any(i => i.Unique && i.Predicate == null && SameSet(i.Columns));
            Error(columns[0], order
                ? $"{entity.QualifiedName}: the key order {expected} does not match the order of the table's key of {entity.Table}; {actual}"
                : $"{entity.QualifiedName}: key columns {expected} of {entity.Table} do not identify one row; they are neither the primary key nor covered by a unique index in that order; {actual}");
        }

        private void CheckKey(bool writable)
        {
            if (entity.Key.Parts.Count > 1) { CheckCompositeKey(); return; }
            var key = entity.Id.Column;
            var column = Column(key);
            if (column == null || Table.IsView) return;

            var primary = Table.PrimaryKey.Count == 1 && names.Equals(Table.PrimaryKey[0], key);
            var unique = Table.Indexes.Any(i => i.Unique && i.Predicate == null && i.Columns.Count == 1 && names.Equals(i.Columns[0], key));
            if (!primary && !unique)
                Error(key, $"{entity.QualifiedName}: key column {key} of {entity.Table} does not identify one row; it is neither the primary key nor covered by a unique index");
            else if (!primary && Table.PrimaryKey.Count == 0)
                Warning(key, $"{entity.QualifiedName}: {entity.Table} has no primary key; key column {key} is covered by a unique index only");

            if (!writable) return;
            switch (entity.Storage.KeyGeneration)
            {
                case KeyGeneration.Identity:
                    if (!column.IsIdentity && !(kind == SchemaDialect.PostgreSql && (column.Default?.Contains("nextval(", StringComparison.OrdinalIgnoreCase) ?? false)))
                        Error(key, $"{entity.QualifiedName}: generate is identity but the database does not generate the key {key} of {entity.Table}; it has no identity or serial column");
                    break;
                case KeyGeneration.Default:
                    if (!column.IsIdentity && column.Default == null)
                        Error(key, $"{entity.QualifiedName}: generate is default but the database does not generate the key {key} of {entity.Table}; it has no default and no identity");
                    break;
                case KeyGeneration.Sequence:
                    CheckSequence(key);
                    break;
                case KeyGeneration.None:
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(entity), entity.Storage.KeyGeneration, null);
            }
        }

        private void CheckSequence(string key)
        {
            if (!kind.Sequences) return;
            var name = entity.Storage.Sequence ?? "";
            var dot = name.LastIndexOf('.');
            var (schema, bare) = dot < 0 ? (Table.Schema, name) : (name[..dot], name[(dot + 1)..]);
            if (!sequences.Any(s => names.Equals(s.Name, bare) && names.Equals(s.Schema, schema)))
                Error(key, $"{entity.QualifiedName}: the sequence {name} of key column {key} does not exist in the database");
        }

        private void CheckReference(FieldDef field)
        {
            var target = field.Target!;
            if (!target.Mapped || Table.IsView || Column(field.Column) == null) return;
            var fk = Table.ForeignKeys.FirstOrDefault(f => f.Columns.Count == 1 && names.Equals(f.Columns[0], field.Column));
            if (fk == null)
                Warning(field.Column, $"{entity.QualifiedName}: reference {field.Name} on column {field.Column} of {entity.Table} has no foreign key to {target.Table}");
            else if (!names.Equals(fk.TargetTable, target.Table))
                Error(field.Column, $"{entity.QualifiedName}: reference {field.Name} targets {target.Table} but the foreign key on {field.Column} of {entity.Table} points at {fk.TargetTable}");
        }

        private void CheckUnmapped(HashSet<string> mappedColumns, bool writable)
        {
            foreach (var column in Table.Columns.Where(c => !mappedColumns.Contains(c.Name)))
            {
                if (column.IsGenerated) continue;
                if (writable && !Table.IsView && !column.Nullable && column.Default == null && !column.IsIdentity)
                    Error(column.Name, $"{entity.QualifiedName}: creates would fail because column {column.Name} of {entity.Table} is required (NOT NULL without a default) and is neither mapped nor ignored");
                else
                    Note(column.Name, $"{entity.QualifiedName}: column {column.Name} of {entity.Table} is not mapped; list it or add it to ignore");
            }
        }

        /// <summary>The column the key type needs: <c>integer</c>, the dialect's uuid column (<c>text</c> on SQLite), <c>text</c>.</summary>
        private string KeyColumn(KeyType keyType) => keyType == KeyType.Uuid ? kind.UuidColumn : keyType == KeyType.Int ? "integer" : "text";

        private string BaseType(string type) => MappedSchemaCheck.BaseType(kind, type);

        private bool FamilyFits(FieldType type, TypeFamily family, KeyType keyType = KeyType.Int)
        {
            // A SQLite column without a declared type (a view expression) has no family to compare.
            if (!kind.StrictFamilies && family == TypeFamily.Other) return true;
            if (type is FieldType.Id or FieldType.Ref && keyType != KeyType.Int)
                return keyType == KeyType.Uuid && kind.UuidColumn != "text" ? family == TypeFamily.Uuid : family == TypeFamily.Text;
            return type switch
            {
                FieldType.Id or FieldType.Ref or FieldType.Int => family == TypeFamily.Integer,
                FieldType.Decimal => kind.StrictFamilies ? family == TypeFamily.Decimal : family is TypeFamily.Real or TypeFamily.Decimal or TypeFamily.Integer,
                FieldType.String or FieldType.Enum => family == TypeFamily.Text,
                FieldType.Bool => kind.StrictFamilies ? family == TypeFamily.Boolean : family is TypeFamily.Boolean or TypeFamily.Integer,
                FieldType.Date => kind.StrictFamilies ? family == TypeFamily.Date : family is TypeFamily.Date or TypeFamily.Text,
                FieldType.DateTime => kind.StrictFamilies ? family == TypeFamily.DateTime : family is TypeFamily.DateTime or TypeFamily.Text,
                FieldType.Value => throw new ArgumentOutOfRangeException(nameof(type), type, "value fields are checked by their parts"),
                _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
            };
        }
    }

    private static string Lower(FieldType type) => type.ToString().ToLowerInvariant();
    private static string Lower(KeyType type) => type.ToString().ToLowerInvariant();
    private static string Lower(TypeFamily family) => family.ToString().ToLowerInvariant();

    private static readonly Regex Parameters = new(@"\(([^)]*)\)", RegexOptions.CultureInvariant);

    /// <summary>The type name without size, spaces and case, with the dialect's aliases resolved (<c>int4</c> = <c>integer</c> on
    /// PostgreSQL, <c>integer</c> = <c>int</c> on SQL Server).</summary>
    private static string BaseType(SchemaDialect kind, string type)
    {
        var bare = Parameters.Replace(type, "").ToLowerInvariant().Replace(" ", "", StringComparison.Ordinal);
        return kind.Aliases.TryGetValue(bare, out var canonical) ? canonical : bare;
    }

    /// <summary>True when the declared type and the column's native type are the same type: the same base name after alias
    /// resolution, and the same size when the declaration gives one (<c>max</c> counts as a size).</summary>
    private static bool NativeTypesMatch(SchemaDialect kind, string declared, string native)
    {
        if (BaseType(kind, declared) != BaseType(kind, native)) return false;
        var wanted = Parameters.Match(declared);
        if (!wanted.Success) return true;
        var actual = Parameters.Match(native);
        return actual.Success && Normalise(wanted.Groups[1].Value) == Normalise(actual.Groups[1].Value);

        static string Normalise(string size) =>
            string.Join(",", size.Split(',').Select(p => int.TryParse(p.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
                ? n.ToString(CultureInfo.InvariantCulture) : p.Trim().ToLowerInvariant()));
    }
}
