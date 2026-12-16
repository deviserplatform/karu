using Karu.Data.Dialect;
using Karu.Metamodel;

namespace Karu.Data.PostgreSql.Tests;

/// <summary>The mapped write builder tests of PostgreSQL alone (add-storage-mapping design D8); the golden tests of both
/// providers are in <c>MappedWriteGoldenSqlTests</c>.</summary>
public class MappedWriteGoldenSqlTestsSpecific
{
    private static readonly PostgreSqlWriteBuilder Builder = new();

    private static readonly SoftDeleteDef Flag = new(SoftDeleteKind.Flag, "IsDeleted");

    private static IReadOnlyDictionary<string, object?> Row() =>
        new Dictionary<string, object?> { ["companyName"] = "Acme", ["orderDate"] = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Unspecified) };

    [Fact]
    public void Insert_sequence() => MappedWriteGoldenSqlTests.Golden("insert_sequence",
        Builder.Insert(MappedWriteGoldenSqlTests.MappedWriteEntity("Things", Flag, KeyGeneration.Sequence, sequence: "Sales.things_seq"), Row()));

    [Fact]
    public void Key_none_is_refused_and_unqualified_names_stay_unqualified()
    {
        Assert.Throws<NotSupportedException>(() => Builder.Insert(MappedWriteGoldenSqlTests.MappedWriteEntity("Things", Flag, KeyGeneration.None), Row()));
        var plain = Builder.HardDelete(MappedWriteGoldenSqlTests.MappedWriteEntity("things", SoftDeleteDef.None, deleteMode: DeleteMode.Hard, schema: null), 7);
        Assert.Equal("DELETE FROM \"things\" WHERE \"ThingID\" = @id", plain.Sql);
    }
}
