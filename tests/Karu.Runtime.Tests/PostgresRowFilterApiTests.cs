namespace Karu.Runtime.Tests;

/// <summary>Group 10 on PostgreSQL: the same <see cref="RowFilterApiCases"/> as <see cref="RowFilterApiTests"/> over a fresh
/// schema (row-filters "Row filters on every provider").</summary>
public sealed class PostgresRowFilterApiTests
{
    [PostgresFact] public Task Sales_list_and_total() => RowFilterApiCases.SalesListAndTotal(true);
    [PostgresFact] public Task Sales_lookup() => RowFilterApiCases.SalesLookup(true);
    [PostgresFact] public Task Hidden_record_by_id() => RowFilterApiCases.HiddenRecordById(true);
    [PostgresFact] public Task View_cannot_widen() => RowFilterApiCases.ViewCannotWiden(true);
    [PostgresFact] public Task Hidden_record_on_update_delete_and_command() => RowFilterApiCases.HiddenRecordOnUpdateDeleteAndCommand(true);
    [PostgresFact] public Task Permission_before_visibility() => RowFilterApiCases.PermissionBeforeVisibility(true);
    [PostgresFact] public Task Create_and_read_back_are_not_filtered() => RowFilterApiCases.CreateAndReadBackAreNotFiltered(true);
    [PostgresFact] public Task Throwing_filter_and_unknown_field() => RowFilterApiCases.FailingFilters(true);

    [PostgresFact]
    public async Task Same_rows_as_sqlite()
    {
        var sqlite = await RowFilterApiCases.TranscriptOf(false);
        var postgres = await RowFilterApiCases.TranscriptOf(true);
        Assert.Contains("200", postgres);
        Assert.Contains("404", postgres);
        Assert.Equal(sqlite, postgres);
    }
}
