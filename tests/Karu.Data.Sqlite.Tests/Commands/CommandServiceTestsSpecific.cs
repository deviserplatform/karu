using Dapper;

namespace Karu.Data.Sqlite.Tests.Commands;

/// <summary>The CommandServiceTests case whose body is SQLite's own; the shared tests are in Karu.Tests.CommandServiceTests.</summary>
public class CommandServiceTestsSpecific : IDisposable
{
    private readonly TestSupport.TempDb _db = new();

    public CommandServiceTestsSpecific() => CommandShop.CreateTables(_db.Provider, _db.Open);

    public void Dispose() => _db.Dispose();

    private CommandShop.Db D => new(_db.Provider, _db.Open);

    /// <summary>SQLite serialises writers (the command's transaction holds the write lock), so a concurrent writer
    /// cannot interleave; the seam changes the state inside the command's own transaction instead. The rollback undoes
    /// that change too, so the row ends where it started.</summary>
    [Fact]
    public void Guard_that_misses_because_of_a_concurrent_state_change_is_not_available() =>
        CommandScenarios.Guard_misses_on_a_concurrent_state_change(D,
            (id, entity) => (c, tx) => c.Execute(
                $"UPDATE \"{entity.Table}\" SET \"status\" = 'Discontinued' WHERE \"id\" = {id}", transaction: tx),
            expectedStateAfter: "Draft");
}
