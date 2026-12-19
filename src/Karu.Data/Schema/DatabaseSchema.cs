namespace Karu.Data.Schema;

/// <summary>Dialect-neutral type family of a column (add-storage-mapping design D12).</summary>
public enum TypeFamily
{
    Integer,
    Decimal,
    Real,
    Text,
    Boolean,
    Date,
    DateTime,
    Uuid,
    Binary,
    Json,
    Other,
}

/// <summary>The tables, views and sequences read from a live database.</summary>
/// <param name="Tables">Tables and views, ordered by schema then name.</param>
/// <param name="Sequences">Sequences of the requested schemas (PostgreSQL, SQL Server); empty on SQLite.</param>
public sealed record DatabaseSchema(IReadOnlyList<SchemaTable> Tables, IReadOnlyList<SchemaSequence>? Sequences = null)
{
    public IReadOnlyList<SchemaSequence> Sequences { get; init; } = Sequences ?? [];
}

/// <param name="Schema">The schema the table lives in (<c>main</c> on SQLite).</param>
/// <param name="PrimaryKey">The primary key column names in key order; empty when there is none.</param>
/// <param name="Checks">Check constraints.</param>
/// <param name="HasTriggers">True when at least one user trigger is defined on the table or view.</param>
public sealed record SchemaTable(
    string Schema,
    string Name,
    bool IsView,
    IReadOnlyList<SchemaColumn> Columns,
    IReadOnlyList<string> PrimaryKey,
    IReadOnlyList<SchemaForeignKey> ForeignKeys,
    IReadOnlyList<SchemaIndex> Indexes,
    IReadOnlyList<SchemaCheck> Checks,
    bool HasTriggers);

/// <param name="NativeType">The type as the database reports it (<c>character varying(40)</c>, <c>VARCHAR(40)</c>).</param>
/// <param name="Length">Character length when the type has one.</param>
/// <param name="Default">The default expression text, or null.</param>
/// <param name="IsIdentity">A PostgreSQL identity or serial column, or a SQLite <c>INTEGER PRIMARY KEY</c>.</param>
/// <param name="Collation">The explicit collation of the column, or null.</param>
/// <param name="IsGenerated">The database computes the value: a SQL Server computed column or rowversion; false elsewhere.</param>
public sealed record SchemaColumn(
    string Name,
    string NativeType,
    TypeFamily Family,
    int? Length,
    int? Precision,
    int? Scale,
    bool Nullable,
    string? Default,
    bool IsIdentity,
    string? Collation,
    bool IsGenerated = false);

/// <param name="Name">The constraint name; null where the database does not keep one (SQLite).</param>
public sealed record SchemaForeignKey(
    string? Name,
    IReadOnlyList<string> Columns,
    string TargetSchema,
    string TargetTable,
    IReadOnlyList<string> TargetColumns);

/// <param name="Columns">Key columns in index order; an expression key is reported as its expression text.</param>
/// <param name="Predicate">The partial-index predicate, or null.</param>
public sealed record SchemaIndex(string Name, IReadOnlyList<string> Columns, bool Unique, string? Predicate);

public sealed record SchemaCheck(string? Name, string Expression);

public sealed record SchemaSequence(string Schema, string Name, string NativeType, string? OwnerTable, string? OwnerColumn);

/// <summary>Which schemas and tables to read; null or empty lists mean the connection's current schema and every table.</summary>
public sealed record SchemaFilter(IReadOnlyList<string>? Schemas = null, IReadOnlyList<string>? Tables = null)
{
    public static SchemaFilter All { get; } = new();
}
