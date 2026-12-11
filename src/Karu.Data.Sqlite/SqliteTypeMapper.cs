using Karu.Data.Dialect;
using Karu.Metamodel;

namespace Karu.Data.Sqlite;

public sealed class SqliteTypeMapper : ITypeMapper
{
    public string ColumnType(FieldDef field) => field.Type switch
    {
        FieldType.Id => IdType(field),
        FieldType.Int or FieldType.Bool => Constrain(field, "INTEGER"),
        FieldType.Decimal => Constrain(field, "REAL"),
        FieldType.Ref => Constrain(field, field.Target!.KeyType == KeyType.Int ? "INTEGER" : "TEXT") + $" REFERENCES {Target(field.Target!)}",
        FieldType.String or FieldType.Enum or FieldType.Date or FieldType.DateTime => Constrain(field, "TEXT"),
        // Only parts reach storage (add-children-and-value-objects design D3).
        FieldType.Value => throw new NotSupportedException("value fields are stored as their parts"),
        _ => throw new NotSupportedException(field.Type.ToString()),
    };

    /// <summary>The SQLite version-4 uuid default of a generated uuid key (add-record-keys D5), lowercase.</summary>
    public const string UuidDefault =
        "(lower(hex(randomblob(4))) || '-' || lower(hex(randomblob(2))) || '-4' || substr(lower(hex(randomblob(2))), 2) || '-' " +
        "|| substr('89ab', 1 + (abs(random()) % 4), 1) || substr(lower(hex(randomblob(2))), 2) || '-' || lower(hex(randomblob(6))))";

    /// <summary>The id column of a managed entity by key type (add-record-keys D5); an id that is not read-only is assigned.</summary>
    private static string IdType(FieldDef field)
    {
        var assigned = !field.ReadOnly;
        var column = SqlIdentifiers.Quote(field.Column);
        return field.KeyType switch
        {
            KeyType.Uuid => assigned ? "TEXT NOT NULL PRIMARY KEY" : "TEXT NOT NULL PRIMARY KEY DEFAULT " + UuidDefault,
            KeyType.String => $"TEXT NOT NULL PRIMARY KEY CHECK (length({column}) BETWEEN 1 AND {Max(field)})",
            _ => assigned ? $"INTEGER PRIMARY KEY CHECK ({column} > 0)" : "INTEGER PRIMARY KEY",
        };
    }

    private static string Max(FieldDef field) =>
        (field.Max ?? throw new InvalidOperationException($"The string id of column {field.Column} has no max")).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary><c>"schema"."table" ("key")</c>; for a managed target exactly <c>"table" ("id")</c> (D9). SQLite has no
    /// schemas besides <c>main</c>, so a schema is only written when the target carries one.</summary>
    private static string Target(ReferenceTarget t) =>
        $"{SqlIdentifiers.Table(t.Schema, t.Table)} ({SqlIdentifiers.Quote(t.KeyColumn)})";

    private static string Constrain(FieldDef field, string type) => field.Required ? type + " NOT NULL" : type;
}
