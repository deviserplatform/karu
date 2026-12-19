using System.Text.RegularExpressions;
using Karu.Data.Schema;
using Karu.Metamodel;

namespace Karu.Data.Import;

/// <summary>Turns a <see cref="DatabaseSchema"/> into the application and storage files of a feature
/// (add-db-import design D2-D8). Pure: no I/O, no clock, no environment.</summary>
public static partial class ModelImporter
{
    [GeneratedRegex(@"[A-Za-z_][A-Za-z0-9_.]*\s*\(")]
    private static partial Regex FunctionCallRegex();

    // A SQL Server sequence default, `NEXT VALUE FOR [s].[seq]`, has no parenthesis but generates the key like a call.
    [GeneratedRegex(@"^[\s(]*NEXT\s+VALUE\s+FOR\b", RegexOptions.IgnoreCase)]
    private static partial Regex NextValueRegex();

    private sealed class Pending
    {
        public required SchemaTable Table;
        public SchemaColumn? Key;
        /// <summary>The key columns, in key order, of a composite primary key; null for a single key.</summary>
        public List<SchemaColumn>? KeyColumns;
        public string? Generate;
        public string KeyType = ImportKeyTypes.Int;
        public bool Assigned;
        public int? KeyMax;
        public bool ReadOnly;
        public string EntityName = "";
        public readonly List<(int Column, int Seq, ImportDiagnostic Diagnostic)> Diagnostics = [];
        private int _seq;

        public void Add(ImportSeverity severity, string? column, int columnIndex, string message) =>
            Diagnostics.Add((columnIndex, _seq++, new ImportDiagnostic(severity, Table.Name, column, message)));

        public void Warn(string message) => Add(ImportSeverity.Warning, null, -1, message);
        public void Warn(SchemaColumn column, string message) => Add(ImportSeverity.Warning, column.Name, IndexOf(column), message);
        public void Note(string message) => Add(ImportSeverity.Note, null, -1, message);
        public void Note(SchemaColumn column, string message) => Add(ImportSeverity.Note, column.Name, IndexOf(column), message);
        public int IndexOf(SchemaColumn column) => Table.Columns.ToList().IndexOf(column);
    }

    /// <summary>Imports <paramref name="schema"/>. Nothing throws for odd input; an unknown <c>options.Dialect</c> is an
    /// <see cref="ArgumentException"/>. When no table is selected the result has no entities.</summary>
    public static ImportResult Import(DatabaseSchema schema, ImportOptions options)
    {
        SchemaDialect dialect;
        try { dialect = SchemaDialect.For(options.Dialect); }
        catch (ArgumentException) { throw new ArgumentException($"Unknown dialect '{options.Dialect}'.", nameof(options)); }
        var globs = options.TableGlobs.Distinct(StringComparer.Ordinal).ToList();
        var globRegexes = globs.Select(g => (Glob: g, Regex: GlobRegex(g))).ToList();

        var diagnostics = new List<ImportDiagnostic>();
        var all = schema.Tables
            .Where(t => options.Schema is null || string.Equals(t.Schema, options.Schema, StringComparison.Ordinal))
            .OrderBy(t => t.Name, StringComparer.Ordinal).ThenBy(t => t.Schema, StringComparer.Ordinal)
            .ToList();
        foreach (var (glob, regex) in globRegexes)
            if (!all.Any(t => regex.IsMatch(t.Name)))
                diagnostics.Add(new ImportDiagnostic(ImportSeverity.Warning, glob, null, "no table or view matches this pattern"));
        var selected = globRegexes.Count == 0 ? all : all.Where(t => globRegexes.Any(g => g.Regex.IsMatch(t.Name))).ToList();

        // Pass 1: which tables are imported, and their keys.
        var pendings = selected.Select(t => new Pending { Table = t }).ToList();
        var imported = new List<Pending>();
        foreach (var p in pendings)
        {
            if (Decide(p, dialect)) imported.Add(p);
        }

        // A uuid has no plain field type, so a uuid key part must be a reference to an imported uuid-keyed table.
        foreach (var p in imported.Where(x => x.KeyColumns is not null).ToList())
        {
            var bad = p.KeyColumns!.FirstOrDefault(c => c.Family == TypeFamily.Uuid && !IsUuidReference(p, c, imported));
            if (bad is null) continue;
            p.Warn(bad, $"composite key column '{bad.Name}' is a uuid that does not reference an imported uuid-keyed table, so it cannot be a key part; the table is left out");
            imported.Remove(p);
        }

        // A composite key that another imported table's foreign key points at cannot be referenced yet: read-only.
        foreach (var p in imported.Where(x => x.KeyColumns is not null))
        {
            var referencing = imported
                .Where(q => q.Table.ForeignKeys.Any(f => string.Equals(f.TargetTable, p.Table.Name, StringComparison.Ordinal)
                    && string.Equals(f.TargetSchema, p.Table.Schema, StringComparison.Ordinal)))
                .Select(q => q.Table.Name).Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal).ToList();
            if (referencing.Count == 0) continue;
            p.ReadOnly = true;
            p.Warn($"composite key ({string.Join(", ", p.KeyColumns!.Select(c => c.Name))}) cannot be referenced yet and is referenced by "
                + $"{string.Join(", ", referencing)}; the entity is read-only");
        }

        // Pass 2: entity names.
        var entityScope = new ImportNameScope();
        foreach (var p in imported)
        {
            var name = ImportNames.Entity(p.Table.Name);
            if (name.Warning is not null) p.Warn(name.Warning);
            var claim = entityScope.Claim(name.Name, p.Table.Name);
            if (claim.Warning(name.Name) is { } clash) p.Warn(clash);
            p.EntityName = claim.Name;
        }

        // Pass 3: fields.
        var entries = new List<ImportEntityEntry>();
        foreach (var p in imported) entries.Add(BuildEntity(p, imported, dialect));

        foreach (var p in pendings)
            diagnostics.AddRange(p.Diagnostics.OrderBy(d => d.Column).ThenBy(d => d.Seq).Select(d => d.Diagnostic));

        return new ImportResult(
            ImportYaml.App(entries),
            ImportYaml.Storage(dialect.Name, options.Schema, entries),
            entries.Select(e => e.Name).ToList(),
            diagnostics);
    }

    private static Regex GlobRegex(string glob)
    {
        var pattern = "^" + string.Concat(glob.Select(c => c switch { '*' => ".*", '?' => ".", _ => Regex.Escape(c.ToString()) })) + "$";
        return new Regex(pattern, RegexOptions.CultureInvariant | RegexOptions.Singleline);
    }

    /// <summary>Applies D4 (platform tables, names), D5 (keys) and D6 (left-out tables). Returns true when imported.</summary>
    private static bool Decide(Pending p, SchemaDialect dialect)
    {
        var t = p.Table;
        var kind = t.IsView ? "view" : "table";
        if (t.Name.StartsWith(Naming.ReservedPrefix, StringComparison.OrdinalIgnoreCase))
        {
            p.Note($"{kind} is a platform table; it is not imported");
            return false;
        }
        if (ImportNames.MappedNameProblem(t.Name) is { } nameProblem)
        {
            p.Warn($"{kind} is left out: {nameProblem}");
            return false;
        }

        SchemaColumn? key = null;
        if (t.IsView)
        {
            key = t.Columns.FirstOrDefault(c => ImportTypes.IsInteger(c, dialect));
            if (key is null)
            {
                p.Warn("view has no integer column; it is left out");
                return false;
            }
            if (KeyNameProblem(p, key)) return false;
            p.ReadOnly = true;
            p.Warn(key, $"view is read-only; column '{key.Name}' is its id, confirm that it identifies one row");
        }
        else if (t.PrimaryKey.Count == 1)
        {
            key = t.Columns.FirstOrDefault(c => string.Equals(c.Name, t.PrimaryKey[0], StringComparison.Ordinal));
            if (key is null)
            {
                p.Warn($"primary key column '{t.PrimaryKey[0]}' is not a column of the table; it is left out, no column identifies one row");
                return false;
            }
            if (key.Family == TypeFamily.Integer && !ImportTypes.IsInteger(key, dialect))
            {
                p.Warn(key, $"key '{key.Name}' has type '{key.NativeType.Trim()}', which is not supported; the table is left out");
                return false;
            }
            if (key.Family is not (TypeFamily.Integer or TypeFamily.Uuid or TypeFamily.Text))
            {
                var what = key.Family switch { TypeFamily.DateTime => "timestamp", TypeFamily.Other => null, _ => $"{key.Family}".ToLowerInvariant() };
                p.Warn(key, $"{(what is null ? "" : what + " ")}key '{key.Name}' (type '{key.NativeType.Trim()}') cannot be mapped; the table is left out");
                return false;
            }
            if (KeyNameProblem(p, key)) return false;
            // A default that calls a function (nextval, gen_random_uuid, a random or sequence expression) generates the key; a
            // constant default (`DEFAULT 0`) would give every created row the same key, so the key counts as assigned.
            var generated = key.Default is { } keyDefault && (FunctionCallRegex().IsMatch(keyDefault) || NextValueRegex().IsMatch(keyDefault));
            if (key.Family == TypeFamily.Integer)
            {
                if (key.IsIdentity) p.Generate = "identity";
                else if (generated) p.Generate = "default";
                else p.Assigned = true;
            }
            else if (key.Family == TypeFamily.Uuid)
            {
                p.KeyType = ImportKeyTypes.Uuid;
                if (generated) p.Generate = "default";
                else p.Assigned = true;
            }
            else
            {
                p.KeyType = ImportKeyTypes.String;
                p.Assigned = true;
                p.KeyMax = key.Length is > 0 ? key.Length : ImportTypes.DefaultStringKeyMax;
                if (key.Length is not > 0) p.Warn(key, $"review max of the string key {key.Name}");
            }
        }
        else if (t.PrimaryKey.Count > 1)
        {
            var parts = new List<SchemaColumn>();
            foreach (var name in t.PrimaryKey)
            {
                var part = t.Columns.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.Ordinal));
                if (part is null)
                {
                    p.Warn($"primary key column '{name}' is not a column of the table; it is left out, no column identifies one row");
                    return false;
                }
                if (!(ImportTypes.IsInteger(part, dialect) || part.Family is TypeFamily.Uuid or TypeFamily.Text))
                {
                    p.Warn(part, $"composite key column '{part.Name}' has type '{part.NativeType.Trim()}', which cannot be a key part; the table is left out");
                    return false;
                }
                if (KeyNameProblem(p, part)) return false;
                parts.Add(part);
            }
            p.KeyColumns = parts;
        }
        else
        {
            var index = t.Indexes
                .Where(i => i.Unique && i.Predicate is null && i.Columns.Count == 1)
                .OrderBy(i => i.Name, StringComparer.Ordinal)
                .Select(i => (Index: i, Column: t.Columns.FirstOrDefault(c => string.Equals(c.Name, i.Columns[0], StringComparison.Ordinal))))
                .FirstOrDefault(x => x.Column is { Nullable: false } c && ImportTypes.IsInteger(c, dialect));
            key = index.Column;
            if (key is null)
            {
                p.Warn("no column identifies one row (no primary key and no unique integer column); the table is left out");
                return false;
            }
            if (KeyNameProblem(p, key)) return false;
            p.ReadOnly = true;
            p.Warn(key, $"no primary key; column '{key.Name}' (unique index '{index.Index.Name}') is used as its id and the entity is read-only");
        }

        p.Key = key;
        if (t.HasTriggers) p.Note($"{kind} has triggers; Karu does not see what the triggers change");
        return true;
    }

    private static bool IsUuidReference(Pending p, SchemaColumn column, List<Pending> imported) =>
        p.Table.ForeignKeys.Any(f => f.Columns.Count == 1 && string.Equals(f.Columns[0], column.Name, StringComparison.Ordinal)
            && f.TargetColumns.Count == 1
            && imported.Any(x => x.KeyColumns is null && x.Key is not null && x.KeyType == ImportKeyTypes.Uuid
                && string.Equals(x.Table.Name, f.TargetTable, StringComparison.Ordinal)
                && string.Equals(x.Table.Schema, f.TargetSchema, StringComparison.Ordinal)
                && string.Equals(x.Key.Name, f.TargetColumns[0], StringComparison.Ordinal)));

    private static bool KeyNameProblem(Pending p, SchemaColumn key)
    {
        if (ImportNames.MappedNameProblem(key.Name) is not { } problem) return false;
        p.Warn(key, $"key column '{key.Name}' cannot be mapped ({problem}); the {(p.Table.IsView ? "view" : "table")} is left out");
        return true;
    }

    private static ImportEntityEntry BuildEntity(Pending p, List<Pending> imported, SchemaDialect dialect)
    {
        var t = p.Table;
        var key = p.Key;
        var fields = new List<ImportFieldEntry>();
        var ignore = new List<string>();
        var scope = ImportNameScope.ForFields();
        var fieldOf = new Dictionary<string, string>(StringComparer.Ordinal);

        // Qualifying references per column: first by (target table, name) wins.
        var fks = t.ForeignKeys
            .OrderBy(f => f.TargetTable, StringComparer.Ordinal).ThenBy(f => f.Name ?? "", StringComparer.Ordinal)
            .ToList();
        var referenceOf = new Dictionary<string, (SchemaForeignKey Fk, Pending Target)>(StringComparer.Ordinal);

        foreach (var fk in fks)
        {
            var columns = fk.Columns.Select(n => t.Columns.FirstOrDefault(c => string.Equals(c.Name, n, StringComparison.Ordinal)))
                .Where(c => c is not null).Select(c => c!).ToList();
            var targetName = fk.TargetSchema.Length == 0 || string.Equals(fk.TargetSchema, t.Schema, StringComparison.Ordinal)
                ? fk.TargetTable : $"{fk.TargetSchema}.{fk.TargetTable}";
            var target = imported.FirstOrDefault(x => string.Equals(x.Table.Name, fk.TargetTable, StringComparison.Ordinal)
                && string.Equals(x.Table.Schema, fk.TargetSchema, StringComparison.Ordinal));
            string? reason = null;
            if (target?.KeyColumns is { } targetKey)
                reason = $"target `{targetName}` has the composite key ({string.Join(", ", targetKey.Select(c => c.Name))}), which cannot be referenced yet";
            else if (fk.Columns.Count > 1) reason = $"it has {fk.Columns.Count} columns";
            else if (columns.Count == 1 && key is not null && ReferenceEquals(columns[0], key)) reason = "the column is the key of this entity";
            else if (target is null) reason = $"target `{targetName}` is not imported";
            else if (fk.TargetColumns.Count != 1 || !string.Equals(fk.TargetColumns[0], target.Key!.Name, StringComparison.Ordinal))
                reason = $"it targets column `{(fk.TargetColumns.Count == 0 ? "" : fk.TargetColumns[0])}`, not the key of `{targetName}`";
            if (reason is null && columns.Count == 1 && !ImportTypes.HoldsKey(columns[0], target!.KeyType, dialect))
                reason = $"column '{columns[0].Name}' is not {ImportKeyTypes.Article(target.KeyType)}";
            if (reason is null && columns.Count == 1)
            {
                var col = columns[0];
                if (referenceOf.TryGetValue(col.Name, out var winner))
                    reason = $"column '{col.Name}' is already a reference to `{winner.Fk.TargetTable}`";
                else
                {
                    referenceOf[col.Name] = (fk, target!);
                    continue;
                }
            }
            foreach (var col in columns)
                p.Warn(col, $"foreign key is not a reference: {reason}");
        }

        var uniqueColumns = t.Indexes
            .Where(i => i.Unique && i.Predicate is null && i.Columns.Count == 1)
            .Select(i => i.Columns[0]).ToHashSet(StringComparer.Ordinal);

        foreach (var col in t.Columns)
        {
            if (key is not null && ReferenceEquals(col, key)) continue;
            var isKeyPart = p.KeyColumns?.Contains(col) == true;
            void RequireWritable()
            {
                if (p.ReadOnly || !ImportTypes.IsRequired(col)) return;
                p.ReadOnly = true;
                p.Warn(col, $"column '{col.Name}' is NOT NULL without a default and is not mapped; the entity is read-only");
            }

            // A rowversion or computed column: no field, never required, so it never makes the entity read-only.
            if (col.IsGenerated && !isKeyPart)
            {
                ignore.Add(col.Name);
                p.Note(col, $"column '{col.Name}' is generated by the database; it is ignored");
                continue;
            }

            if (ImportNames.MappedNameProblem(col.Name) is { } problem)
            {
                p.Warn(col, $"column '{col.Name}' is left unlisted: {problem}");
                RequireWritable();
                continue;
            }

            if (referenceOf.TryGetValue(col.Name, out var reference))
            {
                var name = ImportNames.Reference(col.Name);
                var field = Claim(p, scope, name, col);
                fieldOf[col.Name] = field;
                fields.Add(new ImportFieldEntry(field, reference.Target.EntityName, isKeyPart || ImportTypes.IsRequired(col), false, null, null, null,
                    col.Name, ImportTypes.KeyPhysicalType(col, dialect)));
                continue;
            }

            if (isKeyPart)
            {
                // A composite key part is always a required, caller-given field of type int, string or uuid.
                var partName = Claim(p, scope, ImportNames.Field(col.Name), col);
                fieldOf[col.Name] = partName;
                {
                    var part = ImportTypes.Map(col, dialect);
                    if (part.Warning is not null) p.Warn(col, part.Warning);
                    var isText = col.Family == TypeFamily.Text;
                    var max = isText ? part.Shape!.Max ?? ImportTypes.DefaultStringKeyMax : (int?)null;
                    if (isText && part.Shape!.Max is null) p.Warn(col, $"review max of the string key part {col.Name}");
                    fields.Add(new ImportFieldEntry(partName, part.Shape!.TypeName, true, false, max, null, null, col.Name, part.Shape.PhysicalType));
                }
                continue;
            }

            var mapped = ImportTypes.Map(col, dialect);
            if (mapped.Warning is not null) p.Warn(col, mapped.Warning);
            if (mapped.Shape is not { } shape)
            {
                ignore.Add(col.Name);
                RequireWritable();
                continue;
            }
            var fieldName = Claim(p, scope, ImportNames.Field(col.Name), col);
            fields.Add(new ImportFieldEntry(fieldName, shape.TypeName, shape.Required, uniqueColumns.Contains(col.Name),
                shape.Max, shape.Precision, shape.Scale, col.Name, shape.PhysicalType));
        }

        if (p.KeyColumns is { } keyColumns)
            return new ImportEntityEntry(p.EntityName, t.Name, "", null, null, fields, ignore, p.ReadOnly,
                KeyFields: keyColumns.Select(c => fieldOf[c.Name]).ToList());
        return new ImportEntityEntry(p.EntityName, t.Name, key!.Name, p.ReadOnly ? null : p.Generate,
            ImportTypes.KeyPhysicalType(key, dialect), fields, ignore, p.ReadOnly, p.KeyType, p.Assigned, p.KeyMax);
    }

    private static string Claim(Pending p, ImportNameScope scope, ImportName name, SchemaColumn col)
    {
        if (name.Warning is not null) p.Warn(col, name.Warning);
        var claim = scope.Claim(name.Name, col.Name);
        if (claim.Warning(name.Name) is { } clash) p.Warn(col, clash);
        return claim.Name;
    }
}
