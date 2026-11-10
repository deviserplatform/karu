namespace Karu.Runtime.Tests;

/// <summary>Task 7.2 on PostgreSQL: the scenario of <see cref="ValueObjectListApiTests"/> with the same assertions, and
/// every response body byte for byte equal to SQLite's (same order, same NULL placement, same filter results).</summary>
public sealed class PostgresValueObjectListApiTests
{
    [PostgresFact]
    public async Task Customers_by_city_filters_and_views_on_postgresql_like_sqlite()
    {
        Dictionary<string, ValueExchange> sqlite, postgres;
        using (var f = new QueriesRuntimeFactory())
        using (var c = f.SignedInClient())
            sqlite = await ValueObjectListScenario.Run(c);
        using (var f = new PgQueriesRuntimeFactory())
        using (var c = TestSupport.SignIn(f.CreateClient()).GetAwaiter().GetResult())
            postgres = await ValueObjectListScenario.Run(c);

        ValueObjectListScenario.Verify(postgres);
        Assert.Equal(sqlite.Keys, postgres.Keys);
        foreach (var key in sqlite.Keys) Assert.Equal(sqlite[key], postgres[key]);
    }
}
