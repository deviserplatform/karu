using Dapper;

namespace Karu.Data.PostgreSql.Tests.Commands;

/// <summary>The CommandServiceTests case whose body is PostgreSQL's own; the shared tests are in Karu.Tests.CommandServiceTests.</summary>
public class CommandServiceTestsSpecific : IDisposable
{
    private readonly PgSchema _schema = new();

    /// <summary>xUnit does not construct the class for a skipped [PostgresFact], so the schema needs no guard.</summary>
    public CommandServiceTestsSpecific() => CommandShop.CreateTables(_schema.Provider, _schema.Open);

    public void Dispose() => _schema.Dispose();

    private CommandShop.Db D => new(_schema.Provider, _schema.Open);

    /// <summary>A real concurrent change: a second connection (its own pool) commits the state change after the
    /// availability check and before the guarded write. Under READ COMMITTED the guarded UPDATE re-reads the committed
    /// row, its <c>status IN (...)</c> guard misses, and the command writes nothing; the concurrent change stays.</summary>
    [PostgresFact]
    public void Guard_that_misses_because_of_a_concurrent_state_change_is_not_available()
    {
        var other = _schema.NewProvider();
        CommandScenarios.Guard_misses_on_a_concurrent_state_change(D,
            (id, entity) => (_, _) =>
            {
                using var c = other.Connections.Open();
                Assert.Equal(1, c.Execute($"UPDATE \"{entity.Table}\" SET \"status\" = 'Discontinued' WHERE \"id\" = {id}"));
            },
            expectedStateAfter: "Discontinued");
    }
}
