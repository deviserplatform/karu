using System.Text;
using Karu.Data.Schema;
using Karu.Metamodel;

namespace Karu.Data.Migrations;

/// <summary>The outcome of diffing one entity present in both snapshots (add-alter-migrations D5).</summary>
/// <param name="Alter">The table change, or null when nothing differs.</param>
/// <param name="Review">One line per value a reviewer must supply: <c>Catalogue.Product.price: decimal 12,2 to 12,1</c>.</param>
/// <param name="Warnings">Dropped fields and possible renames (D9).</param>
/// <param name="Unsupported">Refused changes of this entity (the 63-byte foreign-key name rule of D8).</param>
public sealed record AlterDiffResult(
    AlterTable? Alter,
    IReadOnlyList<string> Review,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Unsupported);

/// <summary>Diff of one existing entity: field matching by name and <c>renamedFrom</c>, column changes, index changes,
/// the summary, review lines and warnings (add-alter-migrations D3, D5, D6, D9).</summary>
public static class AlterDiff
{
    /// <summary>PostgreSQL shortens identifiers over this many bytes with its own rule (D8).</summary>
    public const int MaxIdentifierBytes = 63;

    /// <summary>Compares the old snapshot table with the new entity. <paramref name="oldSnapshot"/> resolves the
    /// qualified name of old reference targets. The table names must be equal (a changed table is refused by the
    /// caller).</summary>
    public static AlterDiffResult Compare(SnapshotTable old, EntityDef entity, ModelSnapshot oldSnapshot)
    {
        ArgumentNullException.ThrowIfNull(old);
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(oldSnapshot);
        var q = entity.QualifiedName;
        var table = entity.Table;

        // add-record-keys D5: a change of the id (type, assignment, max) is never generated.
        if (old.Columns.FirstOrDefault(c => c.FieldType == "id" && c.Name == entity.Id.Name) is { } oldId)
        {
            var key = entity.Key;
            var (oldKey, newKey) = (Describe(oldId.Key, oldId.Assigned, oldId.Max),
                Describe(ModelSnapshot.KeyText(key.Type), key.Source == KeySource.Declared && key.Assigned, key.Source == KeySource.Declared ? key.MaxLength : null));
            if (oldKey != newKey) return new(null, [], [], [IdChange(q, oldKey, newKey)]);
        }

        var oldOwner = old.Columns.FirstOrDefault(c => c.Owner);
        var newOwner = entity.OwnerField;
        if (oldOwner is null && newOwner is not null)
        {
            // An entity becomes a child only when it already stores the owner column: a required reference to the root
            // with the owner field's name (add-handler-child-collections). Its column, NOT NULL constraint, foreign key
            // and index are those of the owner, so the table keeps them unchanged.
            oldOwner = old.Columns.FirstOrDefault(c => c.Name == newOwner.Name && c.FieldType == "ref" && c.Required
                && c.References == newOwner.Target?.Table);
            if (oldOwner is null)
                return new(null, [], [], [$"{entity.QualifiedName}: an existing entity cannot become a child unless it has a required reference '{newOwner.Name}' to its root"]);
        }
        if (oldOwner is not null && (newOwner is null || oldOwner.References != newOwner.Target?.Table))
            return new(null, [], [], [$"{entity.QualifiedName}: a child entity cannot leave or change its collection"]);
        var oldFields = old.Columns.Where(c => !IsPlatform(c.Name, c.Owner) && !ReferenceEquals(c, oldOwner)).Select(c => OldField(c, oldSnapshot, entity.Fields.Select(f => f.Target).OfType<ReferenceTarget>())).ToList();
        var oldByName = oldFields.ToDictionary(f => f.Name);
        var hints = new Dictionary<FieldDef, List<string>>(ReferenceEqualityComparer.Instance);
        var newFields = new List<FieldDef>();
        foreach (var f in entity.DeclaredFields)
        {
            if (f.ValueObject is not null)
            {
                foreach (var part in f.Parts)
                {
                    var candidates = RenameCandidates(f, part);
                    var clone = new FieldDef(f.StorageName(part), part.Type, part.Column, part.Label, required: part.Required,
                        min: part.Min, max: part.Max, enumValues: part.EnumValues, enumLabels: part.EnumLabels,
                        precision: part.Precision, scale: part.Scale, readOnly: part.ReadOnly, defaultValue: part.Default,
                        renamedFrom: candidates.FirstOrDefault());
                    hints[clone] = candidates;
                    newFields.Add(clone);
                }
            }
            else if (f.HasColumn)
            {
                hints[f] = RenameCandidates(f, null);
                newFields.Add(f);
            }
        }
        var newNames = newFields.Select(f => f.Name).ToHashSet();
        var keyRefusals = (from f in newFields
                           where f.Type == FieldType.Ref
                           join o in oldFields on f.Name equals o.Name
                           where o.Type == FieldType.Ref && o.Target!.KeyType != f.Target!.KeyType
                           select IdChange($"{q}.{f.Name}", ModelSnapshot.KeyText(o.Target!.KeyType), ModelSnapshot.KeyText(f.Target!.KeyType))).ToList();
        if (keyRefusals.Count > 0) return new(null, [], [], keyRefusals);

        // D5 step 1: match by name, then by an applicable renamedFrom hint.
        var match = new Dictionary<FieldDef, FieldDef>(ReferenceEqualityComparer.Instance);
        var matchedOld = new HashSet<string>();
        foreach (var f in newFields)
            if (oldByName.TryGetValue(f.Name, out var o)) { match[f] = o; matchedOld.Add(o.Name); }
        foreach (var f in newFields)
        {
            if (match.ContainsKey(f)) continue;
            foreach (var from in hints[f])
            {
                if (newNames.Contains(from) || matchedOld.Contains(from) || !oldByName.TryGetValue(from, out var o)) continue;
                match[f] = o;
                matchedOld.Add(from);
                break;
            }
        }

        // D5 step 2: column changes in new field order, then drops in old order.
        var columns = new List<ColumnChange>();
        var adds = new List<AddColumn>();
        var alters = new List<AlterColumn>();
        var uniqueFlips = new List<(FieldDef Field, bool Unique)>();
        foreach (var f in newFields)
        {
            if (!match.TryGetValue(f, out var o))
            {
                var add = new AddColumn(f, Conversions.Fill(f));
                adds.Add(add);
                columns.Add(add);
                continue;
            }
            if (o.Unique != f.Unique) uniqueFlips.Add((f, f.Unique));
            if (o.Column != f.Column || TypeDiffers(o, f) || o.Required != f.Required)
            {
                var alter = new AlterColumn(o, f, Conversions.Classify(o, f));
                alters.Add(alter);
                columns.Add(alter);
            }
        }
        var drops = oldFields.Where(o => !matchedOld.Contains(o.Name)).Select(o => new DropColumn(o)).ToList();
        columns.AddRange(drops);

        // D5 step 3: indexes by name.
        var oldIndexes = IndexNames(table, oldFields);
        var dropSet = new HashSet<string>();
        var renamed = new List<(string From, string To)>();
        var wanted = SchemaOperation.Indexes(entity);
        var wantedNames = wanted.Select(IndexName).ToHashSet();
        var existing = oldIndexes.ToHashSet();
        if (oldOwner is not null) existing.Add(new CreateIndex(table, newOwner!.Column).IndexName);
        foreach (var f in newFields)
        {
            if (!match.TryGetValue(f, out var o)) continue;
            var alter = alters.FirstOrDefault(a => ReferenceEquals(a.Field, f));
            foreach (var (oldName, newName) in IndexPairs(table, o, f))
            {
                if (!existing.Contains(oldName)) continue;
                if (alter is { Conversion.Kind: ConversionKind.Review } || !wantedNames.Contains(newName))
                    dropSet.Add(oldName);
                else if (oldName != newName)
                    renamed.Add((oldName, newName));
            }
        }
        foreach (var d in drops)
            foreach (var name in IndexNames(table, [d.Old])) dropSet.Add(name);
        var dropped = oldIndexes.Where(dropSet.Contains).ToList();
        var after = existing.Where(n => !dropSet.Contains(n)).ToHashSet();
        foreach (var (from, to) in renamed) { after.Remove(from); after.Add(to); }
        var created = wanted.Where(op => !after.Contains(IndexName(op))).ToList();

        var review = new List<string>();
        var warnings = new List<string>();
        var unsupported = new List<string>();

        if (columns.Count == 0 && dropped.Count == 0 && renamed.Count == 0 && created.Count == 0)
            return new(null, review, warnings, unsupported);

        // D6 summary, grouped by kind.
        var clauses = new List<string>();
        clauses.AddRange(adds.Select(a => $"add {a.Field.Name}"));
        clauses.AddRange(drops.Select(d => $"drop {d.Old.Name} (data lost)"));
        clauses.AddRange(alters.Where(a => a.Old.Name != a.Field.Name).Select(a => $"rename {a.Old.Name} to {a.Field.Name}"));
        clauses.AddRange(alters.Where(a => TypeDiffers(a.Old, a.Field)).Select(a => $"change {a.Field.Name} ({Describe(a.Old, a.Field)})"));
        clauses.AddRange(alters.Where(a => !a.Old.Required && a.Field.Required).Select(a => $"required {a.Field.Name}"));
        clauses.AddRange(alters.Where(a => a.Old.Required && !a.Field.Required).Select(a => $"optional {a.Field.Name}"));
        clauses.AddRange(uniqueFlips.Where(u => u.Unique).Select(u => $"unique {u.Field.Name}"));
        clauses.AddRange(uniqueFlips.Where(u => !u.Unique).Select(u => $"not unique {u.Field.Name}"));
        var summary = $"{q}: {string.Join("; ", clauses)}";

        // Review lines in summary order: fills of adds, then Review conversions (all are 'change' clauses).
        foreach (var a in adds)
            if (a.Fill is FillReview r) review.Add($"{q}.{a.Field.Name}: {r.Reason}");
        foreach (var a in alters)
            if (a.Conversion is { Kind: ConversionKind.Review, Reason: { } reason }) review.Add($"{q}.{a.Field.Name}: {reason}");

        // D9 warnings: drops, then possible renames (same type, same target for ref, no hint).
        foreach (var d in drops) warnings.Add($"{q}.{d.Old.Name}: dropped; its data is lost");
        foreach (var d in drops)
            foreach (var a in adds)
                if (a.Field.RenamedFrom is null && SameKind(d.Old, a.Field))
                    warnings.Add(PossibleRename(q, d.Old.Name, a.Field.Name));

        // D8: foreign keys addressed by an alter must have reproducible names.
        foreach (var a in alters)
        {
            if (a.Old.Type != FieldType.Ref && a.Field.Type != FieldType.Ref) continue;
            var sameRef = a.Old.Type == FieldType.Ref && a.Field.Type == FieldType.Ref && a.Old.Target!.Table == a.Field.Target!.Table;
            if (sameRef && !a.IsRename) continue;
            var names = new List<string>();
            if (a.Old.Type == FieldType.Ref) names.Add(ForeignKeyName(table, a.Old.Column));
            if (a.Field.Type == FieldType.Ref)
            {
                names.Add(ForeignKeyName(table, a.Field.Column));
                if (a.Conversion.Kind == ConversionKind.Review && !a.IsRename)
                    names.Add(ForeignKeyName(table, Naming.ReservedPrefix + "new_" + a.Field.Column));
            }
            foreach (var n in names.Distinct())
                if (Encoding.UTF8.GetByteCount(n) > MaxIdentifierBytes)
                    unsupported.Add(LongForeignKey(q, a.Field.Name, n));
        }

        return new(new AlterTable(entity, summary, columns, dropped, renamed, created), review, warnings, unsupported);
    }

    /// <summary>The old column names a field (or one part of a value field) may have been renamed from, in priority
    /// order (D5): the declared <c>renamedFrom</c> of the field, of the part, or both. <paramref name="part"/> is null
    /// for a plain field, whose only candidate is its own <c>renamedFrom</c>.</summary>
    public static List<string> RenameCandidates(FieldDef field, FieldDef? part)
    {
        ArgumentNullException.ThrowIfNull(field);
        var candidates = new List<string>();
        if (part is null)
        {
            if (field.RenamedFrom is { } from) candidates.Add(from);
            return candidates;
        }
        if (field.RenamedFrom is { } oldField && part.RenamedFrom is { } oldPart) candidates.Add($"{oldField}.{oldPart}");
        if (field.RenamedFrom is { } of) candidates.Add($"{of}.{part.Name}");
        if (part.RenamedFrom is { } op) candidates.Add($"{field.Name}.{op}");
        return candidates;
    }

    /// <summary>The key text of a snapshot id column in the D5 refusal: the type, then <c>(assigned, max 20)</c> when the
    /// key is assigned or has a maximum, e.g. <c>int</c>, <c>uuid</c>, <c>string (assigned, max 20)</c>.</summary>
    public static string Describe(string? key, bool assigned, int? max)
    {
        var modifiers = new List<string>();
        if (assigned) modifiers.Add("assigned");
        if (max is { } m) modifiers.Add($"max {m}");
        return (key ?? "int") + (modifiers.Count == 0 ? "" : $" ({string.Join(", ", modifiers)})");
    }

    /// <summary>The D5 refusal of a changed id (<paramref name="entity"/> is the entity, or <c>Entity.field</c> for a reference column).</summary>
    public static string IdChange(string entity, string old, string @new) =>
        $"Changing the id of {entity} ({old} to {@new}) needs a reviewed data migration; Karu does not generate it.";

    /// <summary>The D9 warning for a dropped and an added field of the same storage type without a hint.</summary>
    public static string PossibleRename(string entity, string dropped, string added) =>
        $"{entity}.{dropped} removed and {added} added: if this is a rename, add `renamedFrom: {dropped}` to {added}, " +
        $"delete the new scripts, restore migrations/{ModelSnapshot.FileName} and run `karu migrations add` again";

    /// <summary>The D8 refusal text.</summary>
    public static string LongForeignKey(string entity, string field, string name) =>
        $"{entity}.{field}: foreign key name {name} is longer than {MaxIdentifierBytes} bytes";

    /// <summary>PostgreSQL's default name of an inline foreign key: <c>&lt;table&gt;_&lt;column&gt;_fkey</c>.</summary>
    public static string ForeignKeyName(string table, string column) => $"{table}_{column}_fkey";

    /// <summary>Rebuilds the old field of a snapshot column (D3): name, type, column from <see cref="Naming"/>,
    /// required, unique, precision, scale, the reference target (qualified name of the snapshot table with the
    /// referenced table name, else the current model's target for that table, else the table name), and the label <c>new Label(name, name)</c>.</summary>
    public static FieldDef OldField(SnapshotColumn column, ModelSnapshot snapshot, IEnumerable<ReferenceTarget>? currentTargets = null)
    {
        ArgumentNullException.ThrowIfNull(column);
        ArgumentNullException.ThrowIfNull(snapshot);
        var type = ParseType(column.FieldType);
        var isRef = type == FieldType.Ref;
        var keyType = ModelSnapshot.ParseKey(column.Key);
        var target = isRef && column.References is { } refTable
            ? (snapshot.Tables.FirstOrDefault(t => t.Table == refTable) is { } inSnapshot
                ? new ReferenceTarget(inSnapshot.Entity, refTable, KeyType: keyType)
                // A target that is not in the snapshot is a mapped table: take it from the current model (D14).
                : (currentTargets?.FirstOrDefault(t => t.Table == refTable) ?? new ReferenceTarget(refTable, refTable)) with { KeyType = keyType })
            : null;
        var storage = isRef ? Naming.ReferenceColumn(column.Name)
            : string.Join("_", column.Name.Split('.').Select(Naming.Column));
        return new FieldDef(column.Name, type, storage,
            new Label(column.Name, column.Name), column.Required, column.Unique,
            precision: column.Precision, scale: column.Scale, target: target);
    }

    private static FieldType ParseType(string name)
    {
        foreach (var t in Enum.GetValues<FieldType>())
            if (Conversions.TypeName(t) == name) return t;
        throw new FormatException($"Unknown snapshot field type '{name}'");
    }

    private static bool IsPlatform(string name, bool owner) => owner || name == FieldDef.PlatformId.Name || name == FieldDef.PlatformDeletedAt.Name;

    private static bool TypeDiffers(FieldDef o, FieldDef n) =>
        o.Type != n.Type
        || (o.Type == FieldType.Decimal && (o.Precision != n.Precision || o.Scale != n.Scale))
        || (o.Type == FieldType.Ref && o.Target!.Table != n.Target!.Table);

    private static bool SameKind(FieldDef o, FieldDef n) =>
        o.Type == n.Type && (o.Type != FieldType.Ref || o.Target!.Table == n.Target!.Table);

    private static string Describe(FieldDef o, FieldDef n) => (o.Type, n.Type) switch
    {
        (FieldType.Decimal, FieldType.Decimal) => $"decimal {o.Precision},{o.Scale} to {n.Precision},{n.Scale}",
        (FieldType.Ref, FieldType.Ref) => $"ref {o.Target!.QualifiedName} to ref {n.Target!.QualifiedName}",
        _ => $"{Conversions.TypeName(o.Type)} to {Conversions.TypeName(n.Type)}",
    };

    private static string IndexName(SchemaOperation op) => op switch
    {
        CreateUniqueIndex u => u.IndexName,
        CreateIndex i => i.IndexName,
        _ => throw new ArgumentException($"Not an index operation: {op}"),
    };

    /// <summary>Index names of fields in the order of <see cref="SchemaOperation.Indexes"/>: unique ones, then
    /// reference ones.</summary>
    private static List<string> IndexNames(string table, IReadOnlyList<FieldDef> fields) =>
    [
        .. fields.Where(f => f.Unique).Select(f => new CreateUniqueIndex(table, f.Column).IndexName),
        .. fields.Where(f => f.Type == FieldType.Ref).Select(f => new CreateIndex(table, f.Column).IndexName),
    ];

    /// <summary>The old and new names of the same kind of index for a matched pair: <c>ux_</c>, then <c>ix_</c>.</summary>
    private static IEnumerable<(string Old, string New)> IndexPairs(string table, FieldDef o, FieldDef n)
    {
        yield return (new CreateUniqueIndex(table, o.Column).IndexName, new CreateUniqueIndex(table, n.Column).IndexName);
        yield return (new CreateIndex(table, o.Column).IndexName, new CreateIndex(table, n.Column).IndexName);
    }
}
