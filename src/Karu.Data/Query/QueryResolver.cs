using System.Globalization;
using Karu.Data.Dialect;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Metamodel;

namespace Karu.Data.Query;

/// <summary>
/// Validates request parameters against the metamodel and produces dialect-free <see cref="ResolvedQuery"/>s
/// (design D3): root alias <c>t0</c>, one LEFT JOIN per distinct reference-path prefix (alias
/// <c>j_&lt;prefix with '.' → '_'&gt;</c>), output names <c>c0, c1, ...</c>, the live-row filter
/// <c>t0.deleted_at IS NULL</c> ANDed first into every query, LIKE escaping, and <c>id</c> as the sort tie-break.
/// Invalid request parameters become <see cref="QueryError"/>s; an invalid model (unknown entity or path, or a path
/// ending in a computed field that is not stored, KARU907) throws, because the loader has already validated it.
/// </summary>
public static class QueryResolver
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;
    public const int DefaultLookupSize = 20;
    public const int MaxLookupSize = 100;
    public const string RootAlias = "t0";

    /// <summary>The entity list (data API): every column of <see cref="EntityDef.Columns"/> except <c>deletedAt</c>,
    /// plus a display column per reference field; <c>sort</c> is a field name, and a reference sorts by its display
    /// text, then id. A computed field that is not stored is neither selected nor sortable (an unknown sort field,
    /// add-extension-sdk D9); a stored one is an ordinary column.</summary>
    /// <remarks><paramref name="rowFilter"/> (add-conditions-audit-row-filter D8), when set, is ANDed last at the top
    /// level: <c>RAll([live, filter])</c>; its values are converted with <paramref name="values"/>, which is then
    /// required. A null filter leaves the query unchanged.</remarks>
    public static QueryResolution ListQuery(AppModel model, EntityDef entity, ListRequest request,
        ConditionDef? rowFilter = null, IValueConverter? values = null) =>
        ListQuery(Finder(model), entity, request, rowFilter, values);

    /// <summary>As <see cref="ListQuery(AppModel, EntityDef, ListRequest)"/> for an entity without references.</summary>
    public static QueryResolution ListQuery(EntityDef entity, ListRequest request) => ListQuery(NoFinder, entity, request, null, null);

    /// <summary>One live record by id, with the same columns as the entity list.</summary>
    /// <remarks>With a <paramref name="rowFilter"/> (and the <paramref name="values"/> converter it needs) the record is
    /// also required to satisfy it: <c>RAll([live, id = @id, filter])</c>; a hidden record yields no row.</remarks>
    public static ResolvedQuery ById(AppModel model, EntityDef entity, long id, ConditionDef? rowFilter = null,
        IValueConverter? values = null) => ById(Finder(model), entity, RecordKey.Of(id), rowFilter, values);

    /// <summary>As <see cref="ById(AppModel, EntityDef, long, ConditionDef?, IValueConverter?)"/> for an entity without references.</summary>
    public static ResolvedQuery ById(EntityDef entity, long id) => ById(NoFinder, entity, RecordKey.Of(id), null, null);

    /// <summary>One live record by key, with the same columns as the entity list. A uuid or string key is converted to
    /// storage form with <paramref name="values"/>, which is then required (an integer key needs no converter).</summary>
    /// <exception cref="InvalidCastException"><paramref name="id"/> is not a key of the entity's key type.</exception>
    public static ResolvedQuery ByKey(AppModel model, EntityDef entity, RecordKey id, ConditionDef? rowFilter = null,
        IValueConverter? values = null) => ById(Finder(model), entity, id, rowFilter, values);

    /// <summary>
    /// A named query: root <c>id</c> (first, unless selected), the <c>select</c> paths in order, and a display
    /// column after each selected reference field. <c>sort</c> must be a select path and replaces <c>orderBy</c>;
    /// rows end with the root id. Condition values are converted to storage form with <paramref name="values"/>.
    /// <see cref="ListRequest.Filters"/> are parsed with <see cref="UserFilters"/> against
    /// <see cref="ListRequest.AllowedFilters"/> and ANDed after the query's <c>where</c> (design D7); <c>eq</c> on a
    /// path ending in a reference field compares its foreign-key column with the id. <see cref="ListRequest.View"/>,
    /// when set, is resolved like <c>where</c> and ANDed between <c>where</c> and the filters (add-views D7):
    /// <c>Live(All(where, view, f1, f2, ...))</c>.
    /// </summary>
    /// <remarks>A <paramref name="rowFilter"/> of the source entity is ANDed after all of that, last at the top level:
    /// <c>RAll([live, All(where, view, filters), filter])</c> (add-conditions-audit-row-filter D8).</remarks>
    public static QueryResolution NamedQuery(AppModel model, QueryDef query, ListRequest request, IValueConverter values,
        ConditionDef? rowFilter = null)
    {
        var entity = model.FindEntity(query.From)
            ?? throw new InvalidOperationException($"Query {query.QualifiedName}: unknown entity '{query.From}'.");
        var errors = new List<QueryError>();
        var (page, size) = Paging(request, errors);
        if (request.Sort is not null && !query.Select.Contains(request.Sort, StringComparer.Ordinal))
            errors.Add(new("sort", "notSelectable",
                $"sort must be one of the selected paths: {string.Join(", ", query.Select)}."));
        var descending = Dir(request, errors);
        var filters = UserFilters.Parse(model, entity, request.Filters, request.AllowedFilters);
        errors.AddRange(filters.Errors);
        // Design D9: shape errors (400) join the other request errors; bad values (422) only when nothing else is wrong.
        var (paramValues, paramErrors) = QueryParams.Parse(query.Name, query.Params, request.Params, model);
        errors.AddRange(paramErrors.Where(QueryParams.IsShapeError));
        if (errors.Count > 0) return new QueryResolution(null, page, size, errors);
        if (paramErrors.Count > 0) return new QueryResolution(null, page, size, paramErrors);

        var scope = new Scope(Finder(model), entity);
        var select = new List<ResolvedField>();
        if (!query.Select.Contains(entity.Id.Name, StringComparer.Ordinal)) select.Add(scope.Field(entity.Id.Name));
        foreach (var path in query.Select) AddWithDisplay(scope, select, scope.Field(path));

        var sort = new List<ResolvedSort>();
        if (request.Sort is not null) sort.Add(new(SortKey(scope, scope.Field(request.Sort)), descending));
        else sort.AddRange(query.OrderBy.Select(o => new ResolvedSort(SortKey(scope, scope.Field(o.Path)), o.Descending)));
        AddIdTieBreak(scope, sort);

        // Design D7: Live(entity, All(where, view, f1, f2, ...)); the view and the filters are ANDed after where, so
        // they only narrow it.
        var parts = new List<RCondition>();
        // Design D1.1: comparisons of omitted optional parameters are left out; a required one is always supplied here.
        var supplied = paramValues.Keys.ToHashSet(StringComparer.Ordinal);
        var binder = new ParamBinder(query.Params, paramValues, model);
        if (ParamPruning.Prune(query.Where, supplied) is { } where0) parts.Add(Condition(where0, scope, values, binder));
        if (request.View is not null) parts.Add(Condition(request.View, scope, values));
        parts.AddRange(filters.Conditions.Select(f => Compare(f, scope, values)));
        var rest = parts.Count switch { 0 => null, 1 => parts[0], _ => new RAll(parts) };
        var where = Live(entity, rest, RowFilter(rowFilter, scope, values));
        if (binder.Errors.Count > 0) return new QueryResolution(null, page, size, binder.Errors);
        return new QueryResolution(Build(scope, select, where, sort, size, (page - 1) * size), page, size, []);
    }

    /// <summary>
    /// Records for a picker: <c>Select[0]</c> is <c>id</c>; <c>Select[1]</c>, when the display field is not the
    /// id, is the display field with <see cref="ResolvedField.DisplayOf"/> <c>""</c> (the record itself). Ordered
    /// by display text, then id. A non-empty <paramref name="q"/> is an escaped <c>contains</c> on the display
    /// field, or, when the display text is the id, <c>id = q</c> (a <paramref name="q"/> that is not an integer
    /// matches nothing). <paramref name="size"/>: default 20, 1 to 100.
    /// </summary>
    public static QueryResolution Lookup(EntityDef entity, string? q, string? size) =>
        Lookup(NoFinder, entity, q, size, null, null);

    /// <summary>As <see cref="Lookup(EntityDef, string?, string?)"/> with the model, so a <paramref name="rowFilter"/>
    /// path through a reference can join; the filter is ANDed after the search: <c>RAll([live, search, filter])</c>.</summary>
    public static QueryResolution Lookup(AppModel model, EntityDef entity, string? q, string? size,
        ConditionDef? rowFilter = null, IValueConverter? values = null) =>
        Lookup(Finder(model), entity, q, size, rowFilter, values);

    private static QueryResolution Lookup(Func<string, EntityDef> find, EntityDef entity, string? q, string? size,
        ConditionDef? rowFilter, IValueConverter? values)
    {
        var errors = new List<QueryError>();
        var n = DefaultLookupSize;
        if (size is not null && !(TryInt(size, out n) && n is >= 1 and <= MaxLookupSize))
            errors.Add(new("size", "invalid", $"size must be a whole number from 1 to {MaxLookupSize}."));
        if (errors.Count > 0) return new QueryResolution(null, 1, n, errors);

        var scope = new Scope(find, entity);
        var id = scope.Field(entity.Id.Name);
        var select = new List<ResolvedField> { id };
        var key = id;
        if (entity.DisplayField != entity.Id)
        {
            key = scope.Field(entity.DisplayField.Name) with { DisplayOf = "" };
            select.Add(key);
        }

        RCondition? search = null;
        if (!string.IsNullOrEmpty(q))
        {
            var keyType = entity.Key.Type;
            if (key != id)
            {
                search = new RCompare(key, Op.Contains, LikePattern.Contains(q));
                // A uuid or string key also matches the key text exactly (add-record-keys D9).
                if (keyType != KeyType.Int && KeyEquals(id, keyType, q, values) is { } byKey) search = new RAny([search, byKey]);
            }
            else if (keyType == KeyType.Int)
                search = long.TryParse(q, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var qid)
                    ? new RCompare(id, Op.Eq, qid)
                    : new RCompare(id, Op.IsNull, true); // ids are never null: no items
            else search = KeyEquals(id, keyType, q, values) ?? new RCompare(id, Op.IsNull, true);
        }

        var sort = new List<ResolvedSort> { new(key, false) };
        AddIdTieBreak(scope, sort);
        return new QueryResolution(Build(scope, select, Live(entity, search, RowFilter(rowFilter, scope, values)), sort, n, 0), 1, n, []);
    }

    /// <summary><c>key = q</c> when <paramref name="text"/> is a canonical key of <paramref name="type"/> (a uuid in canonical
    /// form, any non-empty text for a string key); null when it is not.</summary>
    private static RCompare? KeyEquals(ResolvedField id, KeyType type, string text, IValueConverter? values)
    {
        if (!RecordKey.TryParse(text, KeyValues.PartType(type), out var key)) return null;
        return new RCompare(id, Op.Eq, StoredKey(id.Field, type, key, values));
    }

    /// <summary>The storage form of a key: the raw <see cref="long"/> of an integer key, else the converter's value (a
    /// <see cref="Guid"/> for a PostgreSQL uuid).</summary>
    private static object StoredKey(FieldDef field, KeyType type, RecordKey key, IValueConverter? values)
    {
        var raw = KeyValues.Raw(type, key);
        if (type == KeyType.Int) return raw;
        if (values is null) throw new ArgumentNullException(nameof(values), $"A {type.ToString().ToLowerInvariant()} key needs the value converter.");
        return values.ToDb(field, raw)!;
    }

    /// <summary>Live rows of <paramref name="target"/> with this id; run the compiled <c>Count</c> statement (0 or 1).</summary>
    public static ResolvedQuery Exists(EntityDef target, long id)
    {
        var scope = new Scope(NoFinder, target);
        var idField = scope.Field(target.Id.Name);
        return Build(scope, [idField], Live(target, new RCompare(idField, Op.Eq, id)), [], null, null);
    }

    /// <summary>As <see cref="Exists(EntityDef, long)"/> for a key of any type; a uuid or string key needs <paramref name="values"/>.</summary>
    public static ResolvedQuery ExistsKey(EntityDef target, RecordKey id, IValueConverter? values = null)
    {
        var scope = new Scope(NoFinder, target);
        var idField = scope.Field(target.Key.Parts[0].Name);
        return Build(scope, [idField], Live(target, KeyMatch.Match(Columns(scope), target, id, values)), [], null, null);
    }

    /// <summary>Live rows of <paramref name="entity"/> whose <paramref name="field"/> holds <paramref name="stored"/> (storage
    /// form), other than the record <paramref name="excludeId"/> when given (add-storage-mapping D1 item 3: the uniqueness
    /// pre-check of a mapped entity); run the compiled <c>Count</c> statement.</summary>
    public static ResolvedQuery UniqueCount(EntityDef entity, FieldDef field, object stored, long? excludeId)
    {
        var scope = new Scope(NoFinder, entity);
        var idField = scope.Field(entity.Id.Name);
        RCondition rest = new RCompare(scope.Field(field.Name), Op.Eq, stored);
        if (excludeId is { } self) rest = new RAll([rest, new RCompare(idField, Op.Ne, self)]);
        return Build(scope, [idField], Live(entity, rest), [], null, null);
    }

    /// <summary>As <see cref="UniqueCount(EntityDef, FieldDef, object, long?)"/> for a key of any type; a uuid or string key
    /// needs <paramref name="values"/>.</summary>
    public static ResolvedQuery UniqueCountKey(EntityDef entity, FieldDef field, object stored, RecordKey? excludeId, IValueConverter? values = null)
    {
        var scope = new Scope(NoFinder, entity);
        var idField = scope.Field(entity.Key.Parts[0].Name);
        RCondition rest = new RCompare(scope.Field(field.Name), Op.Eq, stored);
        if (excludeId is { } self)
            rest = new RAll([rest, entity.Key.Parts.Count == 1
                ? new RCompare(idField, Op.Ne, StoredKey(entity.Id, entity.Key.Type, self, values))
                : new RNot(KeyMatch.Match(Columns(scope), entity, self, values))]);
        return Build(scope, [idField], Live(entity, rest), [], null, null);
    }

    /// <summary>
    /// The ids among <paramref name="ids"/> of live <paramref name="entity"/> rows for which
    /// <paramref name="condition"/> holds (design D9): selects only the root <c>id</c>, with
    /// <c>Live(All(id IN ids, condition))</c>, so the live filter comes first, then <c>id IN</c>, then the condition.
    /// A null condition matches every live id. Reference paths in the condition add LEFT JOINs, and condition values
    /// are converted to storage form with <paramref name="values"/>, so the null and case rules are those of
    /// <see cref="NamedQuery"/> (ADR-0002). Rows are ordered by id; there is no LIMIT. Run the compiled <c>Data</c>
    /// statement for the ids (column <c>c0</c>) or <c>Count</c> for how many match. An empty
    /// <paramref name="ids"/> matches nothing.
    /// </summary>
    public static ResolvedQuery Matching(AppModel model, EntityDef entity, IReadOnlyList<long> ids, ConditionDef? condition,
        IValueConverter values)
    {
        var scope = new Scope(Finder(model), entity);
        var id = scope.Field(entity.Id.Name);
        var inIds = new RCompare(id, Op.In, ids.Cast<object?>().ToList());
        RCondition rest = condition is null ? inIds : new RAll([inIds, Condition(condition, scope, values)]);
        return Build(scope, [id], Live(entity, rest), [new ResolvedSort(id, false)], null, null);
    }

    /// <summary>As <see cref="Matching(AppModel, EntityDef, IReadOnlyList{long}, ConditionDef?, IValueConverter)"/> for keys of
    /// any type; the ids are converted to storage form with <paramref name="values"/>.</summary>
    public static ResolvedQuery MatchingKeys(AppModel model, EntityDef entity, IReadOnlyList<RecordKey> ids, ConditionDef? condition,
        IValueConverter values)
    {
        var scope = new Scope(Finder(model), entity);
        var id = scope.Field(entity.Key.Parts[0].Name);
        var select = entity.Key.Parts.Select(p => scope.Field(p.Name)).ToList();
        // A composite key has no portable IN tuple: an OR of per-key AND groups (add-composite-keys D3).
        RCondition inIds = entity.Key.Parts.Count == 1
            ? new RCompare(id, Op.In, ids.Select(k => (object?)StoredKey(entity.Id, entity.Key.Type, k, values)).ToList())
            : AnyKey(scope, entity, ids, values);
        RCondition rest = condition is null ? inIds : new RAll([inIds, Condition(condition, scope, values)]);
        return Build(scope, select, Live(entity, rest), KeySort(scope, entity), null, null);
    }

    /// <summary>
    /// The snapshot source values of the live <paramref name="target"/> records <paramref name="ids"/>
    /// (add-reference-snapshot D3): the root <c>id</c>, then each of <paramref name="paths"/> (from the target, through
    /// references: <c>sku</c>, <c>category.taxClass</c>, <c>billing.city</c>) with the LEFT JOINs of query paths, under
    /// <c>Live(id IN ids)</c>, ordered by id. Run the compiled <c>Data</c> statement; an empty <paramref name="ids"/>
    /// matches nothing.
    /// </summary>
    public static ResolvedQuery Snapshots(AppModel model, EntityDef target, IReadOnlyList<long> ids, IReadOnlyList<string> paths)
    {
        var scope = new Scope(Finder(model), target);
        var id = scope.Field(target.Id.Name);
        var select = new List<ResolvedField> { id };
        select.AddRange(paths.Select(scope.Field));
        return Build(scope, select, Live(target, new RCompare(id, Op.In, ids.Cast<object?>().ToList())), [new ResolvedSort(id, false)], null, null);
    }

    /// <summary>As <see cref="Snapshots(AppModel, EntityDef, IReadOnlyList{long}, IReadOnlyList{string})"/> for keys of any
    /// type, converted to storage form with <paramref name="values"/>.</summary>
    public static ResolvedQuery SnapshotsOfKeys(AppModel model, EntityDef target, IReadOnlyList<RecordKey> ids, IReadOnlyList<string> paths,
        IValueConverter? values)
    {
        var scope = new Scope(Finder(model), target);
        var id = scope.Field(target.Key.Parts[0].Name);
        var select = target.Key.Parts.Select(p => scope.Field(p.Name)).ToList();
        select.AddRange(paths.Select(scope.Field));
        RCondition match = target.Key.Parts.Count == 1
            ? new RCompare(id, Op.In, ids.Select(k => (object?)StoredKey(target.Id, target.Key.Type, k, values)).ToList())
            : AnyKey(scope, target, ids, values);
        return Build(scope, select, Live(target, match), KeySort(scope, target), null, null);
    }

    /// <summary>
    /// Live rows of <paramref name="referencing"/> whose reference field <paramref name="reference"/> holds
    /// <paramref name="id"/> (design D6, D9); run the compiled <c>Count</c> statement. When the reference targets
    /// <paramref name="referencing"/> itself, the row whose own id is <paramref name="id"/> is left out, so a record
    /// that references itself does not count as used.
    /// </summary>
    public static ResolvedQuery ReferencedBy(EntityDef referencing, FieldDef reference, long id)
    {
        if (reference.Type != FieldType.Ref || referencing.Field(reference.Name) != reference)
            throw new ArgumentException($"{reference.Name} is not a reference field of {referencing.Name}.", nameof(reference));
        var scope = new Scope(NoFinder, referencing);
        var idField = scope.Field(referencing.Id.Name);
        var fk = new RCompare(scope.Field(reference.Name), Op.Eq, id);
        RCondition rest = reference.Target!.QualifiedName == referencing.QualifiedName
            ? new RAll([fk, new RCompare(idField, Op.Ne, id)])
            : fk;
        return Build(scope, [idField], Live(referencing, rest), [], null, null);
    }

    /// <summary>As <see cref="ReferencedBy(EntityDef, FieldDef, long)"/> for a key of any type (the reference's target key);
    /// a uuid or string key needs <paramref name="values"/>.</summary>
    public static ResolvedQuery ReferencedByKey(EntityDef referencing, FieldDef reference, RecordKey id, IValueConverter? values = null)
    {
        if (reference.Type != FieldType.Ref || referencing.Field(reference.Name) != reference)
            throw new ArgumentException($"{reference.Name} is not a reference field of {referencing.Name}.", nameof(reference));
        var scope = new Scope(NoFinder, referencing);
        var idField = scope.Field(referencing.Key.Parts[0].Name);
        var refField = scope.Field(reference.Name);
        var fk = new RCompare(refField, Op.Eq, StoredKey(reference, reference.Target!.KeyType, id, values));
        // A self reference never has a composite key (references to composite entities are refused), so this branch keeps one part.
        RCondition rest = reference.Target!.QualifiedName == referencing.QualifiedName
            ? new RAll([fk, new RCompare(idField, Op.Ne, StoredKey(referencing.Id, referencing.Key.Type, id, values))])
            : fk;
        return Build(scope, [idField], Live(referencing, rest), [], null, null);
    }

    private static QueryResolution ListQuery(Func<string, EntityDef> find, EntityDef entity, ListRequest request,
        ConditionDef? rowFilter, IValueConverter? values)
    {
        var errors = new List<QueryError>();
        var (page, size) = Paging(request, errors);

        var sortName = request.Sort ?? entity.Key.Parts[0].Name;
        var sortField = entity.HasDeletedAt && sortName == entity.DeletedAt.Name ? null : entity.Field(sortName);
        if (sortField is { HasColumn: false }) sortField = null; // calculated on read: no column to sort by (D9)
        if (sortField is null)
            errors.Add(new("sort", "unknownField", $"{entity.Name} has no field '{sortName}' to sort by."));
        var descending = Dir(request, errors);
        if (errors.Count > 0) return new QueryResolution(null, page, size, errors);

        var scope = new Scope(find, entity);
        var select = EntityColumns(scope, entity);
        var sort = new List<ResolvedSort> { new(SortKey(scope, scope.Field(sortName)), descending) };
        AddIdTieBreak(scope, sort);
        return new QueryResolution(Build(scope, select, Live(entity, null, RowFilter(rowFilter, scope, values)), sort, size, (page - 1) * size), page, size, []);
    }

    private static ResolvedQuery ById(Func<string, EntityDef> find, EntityDef entity, RecordKey id, ConditionDef? rowFilter,
        IValueConverter? values)
    {
        var scope = new Scope(find, entity);
        var select = EntityColumns(scope, entity);
        var where = Live(entity, KeyMatch.Match(Columns(scope), entity, id, values), RowFilter(rowFilter, scope, values));
        return Build(scope, select, where, [], 1, null);
    }

    private static List<ResolvedField> EntityColumns(Scope scope, EntityDef entity)
    {
        var select = new List<ResolvedField>();
        foreach (var f in entity.Fields.Where(f => !entity.HasDeletedAt || f.Name != entity.DeletedAt.Name))
        {
            if (f.Type == FieldType.Value)
            {
                foreach (var part in f.Parts)
                    select.Add(new ResolvedField(f.StorageName(part), RootAlias, part.Column, part, ""));
                continue;
            }
            if (f.HasColumn) AddWithDisplay(scope, select, scope.Field(f.Name));
        }
        return select;
    }

    private static void AddWithDisplay(Scope scope, List<ResolvedField> select, ResolvedField field)
    {
        select.Add(field);
        if (Display(scope, field) is { } display) select.Add(display);
    }

    /// <summary>The display column of a reference field reached by <paramref name="field"/>'s path; null when the
    /// field is not a reference or the target's display text is its id (then the reference value itself is it).</summary>
    private static ResolvedField? Display(Scope scope, ResolvedField field)
    {
        if (field.Field.Type != FieldType.Ref) return null;
        var target = scope.Find(field.Field.Target!.QualifiedName);
        if (target.DisplayField == target.Id) return null;
        return scope.Field(field.Path + "." + target.DisplayField.Name) with { DisplayOf = field.Path };
    }

    /// <summary>A reference sorts by its display text; anything else by itself.</summary>
    private static ResolvedField SortKey(Scope scope, ResolvedField field) => Display(scope, field) ?? field;

    /// <summary>Appends every key column not already sorted, in key order (one entry for a single-part key).</summary>
    private static void AddIdTieBreak(Scope scope, List<ResolvedSort> sort)
    {
        foreach (var part in scope.Root.Key.Parts)
            if (!sort.Any(s => s.Field.TableAlias == RootAlias && s.Field.Field == part))
                sort.Add(new ResolvedSort(scope.Field(part.Name), false));
    }

    /// <summary>Ascending by every key column, in key order.</summary>
    private static List<ResolvedSort> KeySort(Scope scope, EntityDef entity) =>
        entity.Key.Parts.Select(p => new ResolvedSort(scope.Field(p.Name), false)).ToList();

    /// <summary>An OR of per-key AND groups; no key matches nothing (an empty IN, as for a single-part key).</summary>
    private static RCondition AnyKey(Scope scope, EntityDef entity, IReadOnlyList<RecordKey> ids, IValueConverter? values) =>
        ids.Count == 0
            ? new RCompare(scope.Field(entity.Key.Parts[0].Name), Op.In, new List<object?>())
            : new RAny(ids.Select(k => KeyMatch.Match(Columns(scope), entity, k, values)).ToList());

    private static Func<FieldDef, ResolvedField> Columns(Scope scope) => f => scope.Field(f.Name);

    /// <summary>ADR-0022: the root's live condition (<see cref="LiveCondition"/>) comes before any other condition; a
    /// mapped table without soft delete has none.</summary>
    private static RCondition? Live(EntityDef entity, RCondition? rest, RCondition? rowFilter = null)
    {
        var parts = new List<RCondition>();
        if (LiveCondition.For(entity, RootAlias) is { } live) parts.Add(live);
        if (rest is not null) parts.Add(rest);
        if (rowFilter is not null) parts.Add(rowFilter);
        return parts.Count == 0 ? null : new RAll(parts);
    }

    /// <summary>The row filter as a resolved condition (its reference paths add their joins to the scope), or null for
    /// none. It needs the converter that the other conditions use.</summary>
    private static RCondition? RowFilter(ConditionDef? rowFilter, Scope scope, IValueConverter? values)
    {
        if (rowFilter is null) return null;
        ArgumentNullException.ThrowIfNull(values, "values");
        return Condition(rowFilter, scope, values);
    }

    private static ResolvedQuery Build(Scope scope, List<ResolvedField> select, RCondition? where,
        IReadOnlyList<ResolvedSort> sort, int? limit, int? offset)
    {
        var named = select.Select((f, i) => f with { OutputName = "c" + i.ToString(CultureInfo.InvariantCulture) }).ToList();
        return new ResolvedQuery(scope.Root.Table, RootAlias, named, scope.Joins.ToList(), where, sort, limit, offset, scope.Root.Schema);
    }

    private static RCondition Condition(ConditionDef c, Scope scope, IValueConverter values, ParamBinder? binder = null) => c switch
    {
        CondAll a => new RAll(a.Items.Select(i => Condition(i, scope, values, binder)).ToList()),
        CondAny a => new RAny(a.Items.Select(i => Condition(i, scope, values, binder)).ToList()),
        CondNot n => new RNot(Condition(n.Inner, scope, values, binder)),
        CondCompare cmp => Compare(cmp, scope, values, binder),
        _ => throw new NotSupportedException(c.GetType().Name),
    };

    /// <summary>Replaces a <see cref="ParamRef"/> by the request's typed value, then converts and escapes it like a
    /// literal; the value goes into <see cref="RCompare.Value"/>, never into SQL text (design D9).</summary>
    private static RCompare Compare(CondCompare c, Scope scope, IValueConverter values, ParamBinder? binder = null)
    {
        if (c.Value is not ParamRef pr) return CompareLiteral(c, scope, values);
        if (binder is null || !binder.Values.TryGetValue(pr.Name, out var value))
            throw new InvalidOperationException($"Condition on '{c.Path}' uses parameter '{pr.Name}', which has no value here.");
        try { return CompareLiteral(c with { Value = value }, scope, values, parameter: true); }
        catch (ValueConversionException)
        {
            // A typed value outside the dialect's supported range is a request error (422).
            var def = binder.Defs.First(d => d.Name == pr.Name);
            if (binder.Errors.All(e => e.Parameter != QueryParams.Key(pr.Name)))
                binder.Errors.Add(new(QueryParams.Key(pr.Name), QueryParams.InvalidCode, QueryParams.InvalidMessage(def, binder.Model)));
            return new RCompare(scope.Field(c.Path), Op.IsNull, true);
        }
    }

    private sealed class ParamBinder(IReadOnlyList<QueryParamDef> defs, IReadOnlyDictionary<string, object> parsed, AppModel model)
    {
        public IReadOnlyList<QueryParamDef> Defs { get; } = defs;
        public IReadOnlyDictionary<string, object> Values { get; } = parsed;
        public AppModel Model { get; } = model;
        public List<QueryError> Errors { get; } = [];
    }

    private static RCompare CompareLiteral(CondCompare c, Scope scope, IValueConverter values, bool parameter = false)
    {
        var field = scope.Field(c.Path);
        var fd = field.Field;
        object? ConvertValue(object? value) => parameter ? values.ToQueryParameter(fd, value) : values.ToDb(fd, value);
        return c.Op switch
        {
            CondOp.IsNull => new RCompare(field, Op.IsNull, c.Value is not false),
            CondOp.In => new RCompare(field, Op.In,
                ((System.Collections.IEnumerable)c.Value!).Cast<object?>().Select(ConvertValue).ToList()),
            CondOp.Contains => new RCompare(field, Op.Contains, LikePattern.Contains(Text(ConvertValue(c.Value), c))),
            CondOp.StartsWith => new RCompare(field, Op.StartsWith, LikePattern.StartsWith(Text(ConvertValue(c.Value), c))),
            CondOp.Eq => new RCompare(field, Op.Eq, ConvertValue(c.Value)),
            CondOp.Ne => new RCompare(field, Op.Ne, ConvertValue(c.Value)),
            CondOp.Lt => new RCompare(field, Op.Lt, ConvertValue(c.Value)),
            CondOp.Le => new RCompare(field, Op.Le, ConvertValue(c.Value)),
            CondOp.Gt => new RCompare(field, Op.Gt, ConvertValue(c.Value)),
            CondOp.Ge => new RCompare(field, Op.Ge, ConvertValue(c.Value)),
            _ => throw new NotSupportedException(c.Op.ToString()),
        };
    }

    private static string Text(object? stored, CondCompare c) =>
        stored as string ?? throw new InvalidOperationException($"'{c.Op}' on '{c.Path}' needs a text value.");

    private static (int Page, int Size) Paging(ListRequest request, List<QueryError> errors)
    {
        var page = 1;
        if (request.Page is not null && !(TryInt(request.Page, out page) && page >= 1))
            errors.Add(new("page", "invalid", "page must be a whole number of 1 or more."));

        var size = DefaultPageSize;
        if (request.Size is not null && !(TryInt(request.Size, out size) && size is >= 1 and <= MaxPageSize))
            errors.Add(new("size", "invalid", $"size must be a whole number from 1 to {MaxPageSize}."));
        return (page, size);
    }

    private static bool Dir(ListRequest request, List<QueryError> errors)
    {
        switch (request.Dir)
        {
            case null or "asc": return false;
            case "desc": return true;
            default:
                errors.Add(new("dir", "invalid", "dir must be 'asc' or 'desc'."));
                return false;
        }
    }

    private static Func<string, EntityDef> Finder(AppModel model) => qualified =>
        model.FindEntity(qualified) ?? throw new InvalidOperationException($"Unknown entity '{qualified}'.");

    private static readonly Func<string, EntityDef> NoFinder = qualified =>
        throw new InvalidOperationException($"Resolving a reference to '{qualified}' needs the AppModel; use the overload that takes it.");

    private static bool TryInt(string s, out int value) =>
        int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out value);

    /// <summary>Resolves field paths (including reference chains) and collects the joins they need.</summary>
    private sealed class Scope(Func<string, EntityDef> find, EntityDef root)
    {
        private readonly List<ResolvedJoin> _joins = [];
        private readonly Dictionary<string, (string Alias, EntityDef Entity)> _byPrefix = new(StringComparer.Ordinal);

        public EntityDef Root { get; } = root;
        public IReadOnlyList<ResolvedJoin> Joins => _joins;
        public EntityDef Find(string qualifiedName) => find(qualifiedName);

        public ResolvedField Field(string path)
        {
            var segments = path.Split('.');
            var alias = RootAlias;
            var entity = Root;
            var prefix = "";
            for (var i = 0; ; i++)
            {
                var fd = entity.HasDeletedAt && segments[i] == entity.DeletedAt.Name ? null : entity.Field(segments[i]);
                if (fd is null)
                    throw new InvalidOperationException($"{entity.Name} has no field '{segments[i]}' (path '{path}').");
                if (fd.Type == FieldType.Value)
                {
                    // A value field is reached by exactly one part: billing.city -> column billing_city, alias "billing.city".
                    var part = i == segments.Length - 2 ? fd.Part(segments[i + 1]) : null;
                    if (part is null)
                        throw new InvalidOperationException(
                            $"'{segments[i]}' on {entity.Name} is a value field and is reached by exactly one of its parts (path '{path}').");
                    return new ResolvedField(path, alias, part.Column, part, "");
                }
                if (!fd.HasColumn)
                    throw new InvalidOperationException(
                        $"'{segments[i]}' on {entity.Name} is calculated on read and has no column (path '{path}').");
                if (i == segments.Length - 1) return new ResolvedField(path, alias, fd.Column, fd, "");
                if (fd.Type != FieldType.Ref)
                    throw new InvalidOperationException($"'{segments[i]}' on {entity.Name} is not a reference (path '{path}').");

                prefix = prefix.Length == 0 ? segments[i] : prefix + "." + segments[i];
                if (!_byPrefix.TryGetValue(prefix, out var target))
                {
                    var targetEntity = find(fd.Target!.QualifiedName);
                    var joinAlias = "j_" + prefix.Replace('.', '_');
                    _joins.Add(new ResolvedJoin(joinAlias, targetEntity.Table, alias, fd.Column, targetEntity.Id.Column, targetEntity.Schema));
                    target = (joinAlias, targetEntity);
                    _byPrefix[prefix] = target;
                }
                alias = target.Alias;
                entity = target.Entity;
            }
        }
    }
}
