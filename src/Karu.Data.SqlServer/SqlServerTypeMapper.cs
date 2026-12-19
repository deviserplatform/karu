using System.Globalization;
using Karu.Data.Dialect;
using Karu.Metamodel;

namespace Karu.Data.SqlServer;

/// <summary>
/// SQL Server column types (design D6). Text is <c>nvarchar</c> with the byte-order collation <c>Latin1_General_100_BIN2</c>,
/// like SQLite's BINARY and PostgreSQL's <c>"C"</c>, whatever the server's default collation is.
/// </summary>
public sealed class SqlServerTypeMapper : ITypeMapper
{
    /// <summary>The collation of every text column Karu creates.</summary>
    public const string Collation = "Latin1_General_100_BIN2";

    /// <summary>Largest <c>nvarchar(n)</c>; longer text is <c>nvarchar(max)</c>.</summary>
    private const int MaxSized = 4000;

    /// <summary>The size of a column that holds a reference to a string key whose declared max is not known (a target read back
    /// from a JSON file or a snapshot): the largest a string id may have (a primary key holds at most 900 bytes). A foreign key
    /// column must have the length of the column it references, so a known max
    /// (<see cref="ReferenceTarget.KeyMaxLength"/>) is used instead.</summary>
    public const int ReferencedStringKeyLength = 450;

    /// <summary>The column type with its unnamed constraints; the DDL generator uses <see cref="ColumnDefinition"/>.</summary>
    public string ColumnType(FieldDef field) => ColumnDefinition(field, null);

    /// <summary>The column type without constraints names; with <paramref name="collate"/> false text columns carry no
    /// <c>COLLATE</c> clause, so a mapped test table takes the database's collation (add-sqlserver-existing-databases D8, ADR-0048).
    /// Karu's own tables always collate.</summary>
    public string ColumnType(FieldDef field, bool collate) => ColumnDefinition(field, null, collate);

    /// <summary>
    /// The column type, nullability and constraints of <paramref name="field"/>. With a <paramref name="table"/> the
    /// constraints are named <c>pk_&lt;t&gt;</c>, <c>ck_&lt;t&gt;_&lt;c&gt;</c>, <c>df_&lt;t&gt;_&lt;c&gt;</c> and <c>fk_&lt;t&gt;_&lt;c&gt;</c>;
    /// without one SQL Server names them.
    /// </summary>
    public string ColumnDefinition(FieldDef field, string? table, bool collate = true) => field.Type switch
    {
        FieldType.Id => IdType(field, table, collate),
        FieldType.Ref => Constrain(field, StorageType(field, collate))
            + $" {Named("fk", table, field.Column)}REFERENCES {ForeignKeyTarget(field.Target!)}",
        _ => Constrain(field, StorageType(field, collate)),
    };

    /// <summary>
    /// The type of <paramref name="field"/> alone, collation included, with no nullability and no constraint: what
    /// <c>ALTER COLUMN</c> and <c>ADD</c> state (add-sqlserver-migrations D2). A reference gets the type of its target key;
    /// an id gets the type of its key.
    /// </summary>
    /// <exception cref="NotSupportedException">A value field, which is stored as its parts.</exception>
    public static string StorageType(FieldDef field, bool collate = true)
    {
        ArgumentNullException.ThrowIfNull(field);
        return field.Type switch
        {
            FieldType.Id => field.KeyType switch
            {
                KeyType.Uuid => "uniqueidentifier",
                KeyType.String => Text(Max(field), collate),
                _ => "bigint",
            },
            FieldType.Int => "int",
            FieldType.Bool => "bit",
            FieldType.Decimal => string.Create(CultureInfo.InvariantCulture, $"decimal({field.Precision},{field.Scale})"),
            FieldType.Ref => ReferenceType(field.Target!.KeyType, field.Target.KeyMaxLength, collate),
            FieldType.String => field.Unique ? UniqueText(field.Max, collate) : Text(field.Max, collate),
            FieldType.Enum => field.Unique ? UniqueText(null, collate) : Text(null, collate),
            FieldType.Date => "date",
            FieldType.DateTime => "datetimeoffset(3)",
            // Only parts reach storage (add-children-and-value-objects design D3).
            FieldType.Value => throw new NotSupportedException("value fields are stored as their parts"),
            _ => throw new NotSupportedException(field.Type.ToString()),
        };
    }

    /// <summary>The column type of a reference to a target of this key type (add-record-keys D5).</summary>
    public static string ReferenceType(KeyType key, int? max = null, bool collate = true) => key switch
    {
        KeyType.Uuid => "uniqueidentifier",
        KeyType.String => Text(max ?? ReferencedStringKeyLength, collate),
        _ => "bigint",
    };

    /// <summary><c>nvarchar(n)</c> or <c>nvarchar(max)</c>, with the BIN2 collation unless <paramref name="collate"/> is false.</summary>
    private static string Text(decimal? max, bool collate = true) =>
        (max is { } n and > 0 and <= MaxSized ? string.Create(CultureInfo.InvariantCulture, $"nvarchar({(int)n})") : "nvarchar(max)")
        + (collate ? " COLLATE " + Collation : "");

    /// <summary>The size of a unique text column that would otherwise be <c>nvarchar(max)</c>: 850 characters are 1700 bytes, the
    /// largest index key of a nonclustered index.</summary>
    private const int UniqueUnboundedLength = 850;

    /// <summary>
    /// Text of a unique column. <c>nvarchar(max)</c> cannot carry a unique index (error 1919), so a unique string without a max,
    /// with max 0 or above 4000, and every unique enum is <c>nvarchar(850)</c>. The model loader refuses such fields on SQL Server
    /// (KARU728), so only code-built models reach this rule. A unique string with a max of 1 to 4000 keeps it.
    /// </summary>
    private static string UniqueText(decimal? max, bool collate = true) =>
        max is { } n and > 0 and <= MaxSized ? Text(max, collate) : Text(UniqueUnboundedLength, collate);

    /// <summary>Whether gaining or losing <c>unique</c> changes the column type of this text field: true for an enum and for a
    /// string without a storable <c>max</c> (<c>nvarchar(max)</c> against <c>nvarchar(850)</c>).</summary>
    internal static bool UniqueChangesType(FieldDef field)
    {
        var max = field.Type == FieldType.String ? field.Max : null;
        return field.Type is FieldType.String or FieldType.Enum && Text(max) != UniqueText(max);
    }

    /// <summary>The id column by key type (add-record-keys D5); an id that is not read-only is assigned.</summary>
    private static string IdType(FieldDef field, string? table, bool collate = true)
    {
        var assigned = !field.ReadOnly;
        var column = SqlIdentifiers.Quote(field.Column);
        var pk = $"{Named("pk", table, null)}PRIMARY KEY";
        return field.KeyType switch
        {
            KeyType.Uuid => "uniqueidentifier " + pk + (assigned ? "" : $" {Named("df", table, field.Column)}DEFAULT NEWID()"),
            KeyType.String => Text(Max(field), collate) + $" {pk} {Named("ck", table, field.Column)}CHECK (DATALENGTH({column}) > 0)",
            _ => assigned
                ? $"bigint {pk} {Named("ck", table, field.Column)}CHECK ({column} > 0)"
                : $"bigint IDENTITY(1,1) {pk}",
        };
    }

    private static decimal Max(FieldDef field) =>
        field.Max ?? throw new InvalidOperationException($"The string id of column {field.Column} has no max");

    /// <summary><c>CONSTRAINT "&lt;prefix&gt;_&lt;table&gt;[_&lt;column&gt;]" </c>, or nothing without a table.</summary>
    private static string Named(string prefix, string? table, string? column) =>
        table is null ? "" : "CONSTRAINT " + SqlIdentifiers.Quote(column is null ? $"{prefix}_{table}" : $"{prefix}_{table}_{column}") + " ";

    /// <summary><c>"schema"."table" ("key")</c>; for a managed target exactly <c>"table" ("id")</c>. The text after
    /// <c>REFERENCES</c> in a column definition and in <c>ADD CONSTRAINT ... FOREIGN KEY</c>.</summary>
    public static string ForeignKeyTarget(ReferenceTarget t) =>
        $"{SqlIdentifiers.Table(t.Schema, t.Table)} ({SqlIdentifiers.Quote(t.KeyColumn)})";

    private static string Constrain(FieldDef field, string type) => field.Required ? type + " NOT NULL" : type;
}
