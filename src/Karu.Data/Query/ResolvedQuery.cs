using Karu.Metamodel;

namespace Karu.Data.Query;

/// <summary>A column of the root table. Identifiers come from the metamodel only.</summary>
public sealed record ResolvedField(string Name, string Column, FieldDef Field);

public enum Op { Eq, Ne, Lt, Le, Gt, Ge, In, Contains, StartsWith, IsNull }

public abstract record RCondition;
public sealed record RCompare(ResolvedField Field, Op Op, object? Value) : RCondition;
public sealed record RAll(IReadOnlyList<RCondition> Items) : RCondition;
public sealed record RAny(IReadOnlyList<RCondition> Items) : RCondition;
public sealed record RNot(RCondition Inner) : RCondition;

public sealed record ResolvedSort(ResolvedField Field, bool Descending);

/// <summary>Validated, dialect-free input to every IQueryCompiler.</summary>
public sealed record ResolvedQuery(
    string Table,
    IReadOnlyList<ResolvedField> Select,
    RCondition? Where,
    IReadOnlyList<ResolvedSort> OrderBy,
    int Limit,
    int Offset);
