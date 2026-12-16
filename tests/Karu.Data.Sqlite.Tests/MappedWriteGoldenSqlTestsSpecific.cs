using Karu.Data.Dialect;
using Karu.Metamodel;

namespace Karu.Data.Sqlite.Tests;

/// <summary>The mapped write builder tests of SQLite alone (add-storage-mapping design D8); the golden tests of both providers
/// are in <c>MappedWriteGoldenSqlTests</c>.</summary>
public class MappedWriteGoldenSqlTestsSpecific
{
    private static readonly SqliteWriteBuilder Builder = new();

    private static IReadOnlyDictionary<string, object?> Row() =>
        new Dictionary<string, object?> { ["companyName"] = "Acme", ["orderDate"] = "2026-01-02 03:04:05.000" };

    [Fact]
    public void Sequence_and_none_keys_are_refused_on_sqlite()
    {
        var flag = new SoftDeleteDef(SoftDeleteKind.Flag, "IsDeleted");
        Assert.Throws<NotSupportedException>(() => Builder.Insert(MappedWriteGoldenSqlTests.MappedWriteEntity("Things", flag, KeyGeneration.None), Row()));
        Assert.Throws<NotSupportedException>(() => Builder.Insert(MappedWriteGoldenSqlTests.MappedWriteEntity("Things", flag, KeyGeneration.Sequence), Row()));
    }
}
