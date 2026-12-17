using System.Data.Common;
using System.Text.Json;
using Karu.Data.Dialect;
using Karu.Data.Schema;
using Karu.Metamodel;
using static Karu.Data.SqlServer.Tests.TestSupport;

namespace Karu.Data.SqlServer.Tests;

/// <summary>Code-built models of the group 5 tests: every unique string is bounded (a unique nvarchar(max) cannot be indexed),
/// and the helpers that create their tables and wrap them into an application model.</summary>
internal static class G5Models
{
    private static KeyDef Key(KeyType type, bool assigned, int? max) => new([FieldDef.ForDeclaredId(type, assigned, max)], KeySource.Declared, type,
        assigned, assigned ? KeyGeneration.None : type == KeyType.Uuid ? KeyGeneration.Default : KeyGeneration.Identity, max);

    private static FieldDef Name(string feature, string entity) =>
        new("name", FieldType.String, "name", Label.ForField(feature, entity, "name"), required: true, max: 100);

    /// <summary>Uuid key from the database default.</summary>
    public static EntityDef Shipper() => new("logistics", "Shipper", [Name("logistics", "Shipper")], key: Key(KeyType.Uuid, false, null));

    /// <summary>Uuid key given by the caller.</summary>
    public static EntityDef Carrier() => new("logistics", "Carrier", [Name("logistics", "Carrier")], key: Key(KeyType.Uuid, true, null));

    /// <summary>String key given by the caller, at most 20 characters.</summary>
    public static EntityDef Territory() => new("logistics", "Territory", [Name("logistics", "Territory")], key: Key(KeyType.String, true, 20));

    /// <summary>Integer key given by the caller.</summary>
    public static EntityDef Code() => new("logistics", "Code", [Name("logistics", "Code")], key: Key(KeyType.Int, true, null));

    /// <summary>A Brand with only a name (unique) and a Product that references it.</summary>
    public static EntityDef Brand() => DdlTests.Brand();

    public static EntityDef Product() => DdlTests.ReferencingProduct();

    /// <summary>Composite key (order, product): order references Catalogue.Brand.</summary>
    public static EntityDef OrderLine() => DdlTests.ManagedOrderLine();

    public static AppModel Model(params EntityDef[] entities) => new("backoffice", "Back office",
        entities.GroupBy(e => e.Feature).Select(g => new FeatureDef(g.Key, g.Key, g.ToList(), [])).ToList(),
        new DataSourceDef("default", "sqlserver", null));

    /// <summary>Creates the tables of <paramref name="entities"/>, in the order given (a referenced entity first).</summary>
    public static void CreateTables(IDialectProvider provider, DbConnection connection, params EntityDef[] entities)
    {
        foreach (var entity in entities)
            foreach (var operation in SchemaOperation.ForNewEntity(entity)) Exec(connection, provider.Ddl.Render(operation));
    }

    public static JsonElement Body(params (string Name, object? Value)[] properties) =>
        JsonSerializer.SerializeToElement(properties.ToDictionary(p => p.Name, p => p.Value));
}
