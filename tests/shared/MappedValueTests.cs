using Karu.Data.Dialect;
using Karu.Metamodel;

namespace Karu.Tests;

/// <summary>Error mapping for mapped storage (add-storage-mapping design D8): the default of an error mapper, with fakes only.
/// The value and error tests that need a database of one provider are in <c>MappedValueTestsSpecific</c>.</summary>
public class MappedValueTests
{
    [Fact]
    public void Default_error_mapper_does_not_map_foreign_keys() =>
        Assert.False(((IDbErrorMapper)new NoForeignKeyMapper()).TryMapForeignKey(new FakeDbException()));

    private sealed class FakeDbException : System.Data.Common.DbException;

    private sealed class NoForeignKeyMapper : IDbErrorMapper
    {
        public string? TryMapUnique(System.Data.Common.DbException exception, EntityDef entity) => null;
    }
}
