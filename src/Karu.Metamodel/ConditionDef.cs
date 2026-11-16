namespace Karu.Metamodel;

/// <summary>The ADR-0002 operators.</summary>
public enum CondOp { Eq, Ne, Lt, Le, Gt, Ge, In, Contains, StartsWith, IsNull }

/// <summary>A database-neutral condition tree. Paths are field paths of the query's source entity.</summary>
public abstract record ConditionDef;

/// <summary>Compares a path with a value typed by the path's terminal field: string (string, enum), long (int, id),
/// decimal, bool, DateOnly (date), DateTime (datetime, UTC). For <see cref="CondOp.In"/> the value is an
/// <c>IReadOnlyList&lt;object&gt;</c> of such values; for <see cref="CondOp.IsNull"/> it is null.</summary>
public sealed record CondCompare(string Path, CondOp Op, object? Value) : ConditionDef;

/// <summary>A <see cref="CondCompare.Value"/> that names a query parameter instead of holding a literal. Code-built
/// conditions never contain one unless a test builds it; the query engine replaces it with the request's value.</summary>
public sealed record ParamRef(string Name);

/// <summary>True when every item is true.</summary>
public sealed record CondAll(IReadOnlyList<ConditionDef> Items) : ConditionDef;

/// <summary>True when at least one item is true.</summary>
public sealed record CondAny(IReadOnlyList<ConditionDef> Items) : ConditionDef;

/// <summary>True when the inner condition is false.</summary>
public sealed record CondNot(ConditionDef Inner) : ConditionDef;
