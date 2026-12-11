using Dapper;
using Karu.Data.PostgreSql;
using Karu.Data.Sqlite;

namespace Karu.Data.Providers.Tests;

/// <summary>add-record-keys 6.1 and design D8/D17: one process with both providers. The Dapper <c>Guid</c> handler that
/// the SQLite provider registers binds text on SQLite and must not rewrite a PostgreSQL <c>uuid</c> parameter.</summary>
public sealed class UuidParameterTests
{
    private static readonly Guid Id = Guid.Parse("3f2a9c1e-8d4b-4e6a-9b1c-5d7e0a2f4c68");

    private sealed class UuidParameterPostgresFactAttribute : FactAttribute
    {
        public UuidParameterPostgresFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("KARU_TEST_POSTGRES") is not { Length: > 0 })
                Skip = "KARU_TEST_POSTGRES is not set; PostgreSQL server tests skipped";
        }
    }

    [UuidParameterPostgresFact]
    public void A_postgresql_uuid_parameter_is_not_rewritten_by_the_sqlite_guid_handler()
    {
        var path = Path.Combine(Path.GetTempPath(), $"karu-uuid-{Guid.NewGuid():N}.db");
        try
        {
            // The SQLite provider registers its process-wide Dapper handlers when the host asks it to (RuntimeHost does at start).
            var sqlite = new SqliteProvider(path);
            sqlite.RegisterTypeHandlers();
            using var lite = sqlite.Connections.Open();
            using var provider = new PostgreSqlProvider(Environment.GetEnvironmentVariable("KARU_TEST_POSTGRES"));
            using var pg = provider.Connections.Open();

            var parameters = new Dictionary<string, object?> { ["id"] = Id };

            // SQLite: a Guid parameter is text (the engine itself binds uuid keys as lowercase text, see SqliteValueConverter).
            Assert.Equal("text", lite.ExecuteScalar<string>("SELECT typeof(@id)", new DynamicParameters(parameters)));
            Assert.Equal(Id.ToString("D"), lite.ExecuteScalar<string>("SELECT lower(@id)", new DynamicParameters(parameters)));

            // PostgreSQL in the same process: the parameter stays a uuid, so it compares with a uuid column and round-trips.
            Assert.Equal("uuid", pg.ExecuteScalar<string>("SELECT pg_typeof(@id)::text", new DynamicParameters(parameters)));
            Assert.Equal(Id.ToString("D"), pg.ExecuteScalar<string>("SELECT (@id)::text", new DynamicParameters(parameters)));
            Assert.True(pg.ExecuteScalar<bool>("SELECT @id = '3f2a9c1e-8d4b-4e6a-9b1c-5d7e0a2f4c68'::uuid", new DynamicParameters(parameters)));
        }
        finally
        {
            try { File.Delete(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    [Fact]
    public void A_guid_parameter_is_text_on_sqlite_with_the_handlers_registered()
    {
        var path = Path.Combine(Path.GetTempPath(), $"karu-uuid-{Guid.NewGuid():N}.db");
        try
        {
            var sqlite = new SqliteProvider(path);
            sqlite.RegisterTypeHandlers();
            using var lite = sqlite.Connections.Open();
            Assert.Equal("text", lite.ExecuteScalar<string>("SELECT typeof(@id)", new { id = Id }));
            Assert.Equal(Id.ToString("D"), lite.ExecuteScalar<string>("SELECT lower(@id)", new { id = Id }));

        }
        finally
        {
            try { File.Delete(path); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
