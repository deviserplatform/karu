using Karu.Metamodel;

namespace Karu.Data.Query;

/// <summary>
/// A column reached by a field path. Identifiers come from the metamodel only.
/// </summary>
/// <param name="Path">The field path, e.g. <c>name</c>, <c>brand.name</c>, <c>category.parent.name</c>.</param>
/// <param name="TableAlias">The alias of the table holding the column: <see cref="ResolvedQuery.RootAlias"/> or a join alias.</param>
/// <param name="Column">The column of <see cref="Field"/>.</param>
/// <param name="Field">The terminal field of the path; its type drives value conversion.</param>
/// <param name="OutputName">The column alias in the data statement (<c>c0</c>, <c>c1</c>, ...) for selected fields;
/// empty for fields used only in conditions or sort.</param>
/// <param name="DisplayOf">For a display-text column added by the resolver: the path of the reference field whose
/// display text it holds (e.g. <c>brand</c> for <c>brand.name</c>); null for every other column.</param>
public sealed record ResolvedField(
    string Path, string TableAlias, string Column, FieldDef Field, string OutputName, string? DisplayOf = null);

/// <summary><c>LEFT JOIN [Schema.]Table AS Alias ON ParentAlias.ForeignKeyColumn = Alias.TargetIdColumn</c>.</summary>
public sealed record ResolvedJoin(string Alias, string Table, string ParentAlias, string ForeignKeyColumn, string TargetIdColumn,
    string? Schema = null);

public enum Op { Eq, Ne, Lt, Le, Gt, Ge, In, Contains, StartsWith, IsNull }

public abstract record RCondition;

/// <summary>Values are in storage form. <see cref="Op.In"/>: a list; <see cref="Op.Contains"/> and
/// <see cref="Op.StartsWith"/>: an already escaped LIKE pattern (<see cref="LikePattern"/>);
/// <see cref="Op.IsNull"/>: true for IS NULL, false for IS NOT NULL.</summary>
public sealed record RCompare(ResolvedField Field, Op Op, object? Value) : RCondition;
public sealed record RAll(IReadOnlyList<RCondition> Items) : RCondition;
public sealed record RAny(IReadOnlyList<RCondition> Items) : RCondition;
public sealed record RNot(RCondition Inner) : RCondition;

/// <summary>The field is not true: false or null (PostgreSQL <c>IS NOT TRUE</c>, SQLite <c>IS NOT 1</c>); the live condition
/// of a flag soft-delete column.</summary>
public sealed record RNotTrue(ResolvedField Field) : RCondition;

public sealed record ResolvedSort(ResolvedField Field, bool Descending);

/// <summary>
/// Validated, dialect-free input to every IQueryCompiler (design D3). Joins, the live-row filter and LIKE escaping
/// are already resolved, so a compiler only renders. A top-level <see cref="RAll"/> in <see cref="Where"/> is ANDed
/// item by item; when built by the resolver its first item is the root's <c>deleted_at IS NULL</c>.
/// </summary>
/// <param name="Limit">Null for no LIMIT (e.g. an existence count).</param>
/// <param name="Offset">Null for no OFFSET.</param>
/// <param name="Schema">The schema of <see cref="Table"/> for a mapped table; null for an unqualified table.</param>
public sealed record ResolvedQuery(
    string Table,
    string RootAlias,
    IReadOnlyList<ResolvedField> Select,
    IReadOnlyList<ResolvedJoin> Joins,
    RCondition? Where,
    IReadOnlyList<ResolvedSort> OrderBy,
    int? Limit,
    int? Offset,
    string? Schema = null);
