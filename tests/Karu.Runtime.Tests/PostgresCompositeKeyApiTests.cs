namespace Karu.Runtime.Tests;

/// <summary>Task 6.1 on PostgreSQL: the cases of <see cref="CompositeKeyApiTests"/> over a fresh schema.</summary>
public sealed class PostgresCompositeKeyApiTests
{
    [PostgresFact]
    public async Task A_composite_key_round_trips_through_get_put_and_delete()
    {
        using var factory = new PgCompositeKeyRuntimeFactory();
        await CompositeKeyApiCases.RoundTrip(new RecordKeyApi(factory.CreateClient()));
    }

    [PostgresFact]
    public async Task Wrong_shaped_keys_are_unknown_records_and_a_key_part_is_read_only()
    {
        using var factory = new PgCompositeKeyRuntimeFactory();
        await CompositeKeyApiCases.Refusals(new RecordKeyApi(factory.CreateClient()));
    }
}
