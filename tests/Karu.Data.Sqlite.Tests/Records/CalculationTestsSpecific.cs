using Dapper;

namespace Karu.Data.Sqlite.Tests.Records;

/// <summary>The SQLite side of the calculation tests that cannot be shared (see <c>Karu.Tests.CalculationTests</c>).</summary>
public class CalculationTestsSpecific : IDisposable
{
    private readonly TestSupport.TempDb _db = new();

    public CalculationTestsSpecific() => CalcShop.CreateTables(_db.Provider, _db.Open);

    public void Dispose() => _db.Dispose();

    private CalcShop.Db D => new(_db.Provider, _db.Open);

    /// <summary>SQLite serialises writers, so the seam changes the state inside the command's own transaction; the
    /// rollback undoes it too, so the row ends where it started.</summary>
    [Fact]
    public void Guarded_update_writes_the_computed_column_and_a_concurrent_change_writes_nothing() =>
        CalcScenarios.Guarded_update(D,
            (id, entity) => (c, tx) => c.Execute(
                $"UPDATE \"{entity.Table}\" SET \"status\" = 'Discontinued' WHERE \"id\" = {id}", transaction: tx),
            expectedStateAfter: "Draft");
}
