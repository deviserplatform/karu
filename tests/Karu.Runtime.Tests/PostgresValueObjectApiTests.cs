namespace Karu.Runtime.Tests;

/// <summary>The value-object scenario on PostgreSQL: the same assertions and the same bodies as on SQLite.</summary>
public sealed class PostgresValueObjectApiTests
{
    [PostgresFact]
    public async Task Value_fields_round_trip_validate_and_update_on_postgresql_like_sqlite()
    {
        Dictionary<string, ValueExchange> sqlite, postgres;
        using (var f = new ValuesRuntimeFactory())
        using (var c = f.SignedInClient())
            sqlite = await ValueObjectScenario.Run(c);
        using (var f = new PgValuesRuntimeFactory())
        using (var c = TestSupport.SignIn(f.CreateClient()).GetAwaiter().GetResult())
            postgres = await ValueObjectScenario.Run(c);

        ValueObjectScenario.Assert422AndShapes(postgres);
        Assert.Equal(sqlite.Keys, postgres.Keys);
        foreach (var key in sqlite.Keys) Assert.Equal(sqlite[key], postgres[key]);
    }
}
