using Karu.Data.Dialect;
using Karu.Metamodel;

namespace Karu.Data.Sqlite;

public sealed class SqliteTypeMapper : ITypeMapper
{
    public string ColumnType(FieldDef field) => field.Type switch
    {
        FieldType.Id => "INTEGER PRIMARY KEY",
        FieldType.Int or FieldType.Bool => Constrain(field, "INTEGER"),
        FieldType.Decimal => Constrain(field, "REAL"),
        FieldType.Ref => Constrain(field, "INTEGER") + $" REFERENCES \"{field.Target!.Table}\" (\"id\")",
        FieldType.String or FieldType.Enum or FieldType.Date or FieldType.DateTime => Constrain(field, "TEXT"),
        // Only parts reach storage (add-children-and-value-objects design D3).
        FieldType.Value => throw new NotSupportedException("value fields are stored as their parts"),
        _ => throw new NotSupportedException(field.Type.ToString()),
    };

    private static string Constrain(FieldDef field, string type) => field.Required ? type + " NOT NULL" : type;
}
