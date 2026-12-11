namespace Karu.Runtime.Tests;

/// <summary>Task 14.2 on PostgreSQL: the cases of <see cref="RecordKeyApiTests"/> over a fresh schema (uuid keys bind as
/// uuid, string keys as <c>text COLLATE "C"</c>).</summary>
public sealed class PostgresRecordKeyApiTests
{
    [PostgresFact]
    public async Task Create_read_list_update_and_delete_by_key()
    {
        using var factory = new PgRecordKeyRuntimeFactory();
        await RecordKeyApiCases.Crud(factory.SignedInClient());
    }

    [PostgresFact]
    public async Task Assigned_key_refusals()
    {
        using var factory = new PgRecordKeyRuntimeFactory();
        await RecordKeyApiCases.Refusals(factory.SignedInClient());
    }

    [PostgresFact]
    public async Task Record_approvals_with_a_string_key()
    {
        using var factory = new PgRecordKeyRuntimeFactory();
        await RecordKeyApiCases.Approvals(factory.SignedInClient());
    }
}
