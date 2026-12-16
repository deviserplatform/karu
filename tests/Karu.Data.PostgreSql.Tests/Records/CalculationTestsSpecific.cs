using Dapper;

namespace Karu.Data.PostgreSql.Tests.Records;

/// <summary>The PostgreSQL side of the calculation tests that cannot be shared (see <c>Karu.Tests.CalculationTests</c>).</summary>
public class CalculationTestsSpecific : IDisposable
{
    private readonly PgSchema _schema = new();

    /// <summary>xUnit does not construct the class for a skipped [PostgresFact], so the schema needs no guard.</summary>
    public CalculationTestsSpecific() => CalcShop.CreateTables(_schema.Provider, _schema.Open);

    public void Dispose() => _schema.Dispose();

    private CalcShop.Db D => new(_schema.Provider, _schema.Open);

    /// <summary>A real concurrent change: a second connection (its own pool) commits the state change after the
    /// calculation and before the guarded write; the guard misses and the command writes nothing.</summary>
    [PostgresFact]
    public void Guarded_update_writes_the_computed_column_and_a_concurrent_change_writes_nothing()
    {
        var other = _schema.NewProvider();
        CalcScenarios.Guarded_update(D,
            (id, entity) => (_, _) =>
            {
                using var c = other.Connections.Open();
                Assert.Equal(1, c.Execute($"UPDATE \"{entity.Table}\" SET \"status\" = 'Discontinued' WHERE \"id\" = {id}"));
            },
            expectedStateAfter: "Discontinued");
    }
}
