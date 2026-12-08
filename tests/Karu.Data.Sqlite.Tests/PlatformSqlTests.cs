using Dapper;
using Karu.Data.Platform;
using Karu.Data.Sqlite;
using Xunit;

namespace Karu.Data.Sqlite.Tests;

public sealed class PlatformSqlTests
{
    [Fact]
    public void Platform_queries_are_allowlisted_parameterized_and_inserts_return_generated_ids()
    {
        var path = Path.Combine(Path.GetTempPath(), $"karu-platform-sql-{Guid.NewGuid():N}.db");
        try
        {
            var provider = new SqliteProvider(path);
            var query = provider.QueryCompiler.Compile(new PlatformQuery(PlatformTable.User, [PlatformColumn.Id, PlatformColumn.Subject], PlatformColumn.Subject, "x' OR 1=1 --"));
            Assert.Contains("karu_user", query.Sql);
            Assert.DoesNotContain("x' OR 1=1 --", query.Sql);
            Assert.Contains(query.Parameters.Values, value => Equals(value, "x' OR 1=1 --"));
            Assert.Throws<ArgumentException>(() => provider.QueryCompiler.Compile(new PlatformQuery((PlatformTable)999, [PlatformColumn.Id])));
            new PlatformMigrationRunner(provider.PlatformMigrations).Initialize();
            using var db = provider.Connections.Open();
            var insert = provider.PlatformSql.Insert(new PlatformInsert(PlatformTable.User, new Dictionary<string, object?>
            {
                ["subject"] = "dev:test", ["display_name"] = "Test", ["first_seen_at"] = "2026-01-01 00:00:00.001", ["last_seen_at"] = "2026-01-01 00:00:00.001",
            }));
            Assert.Throws<ArgumentException>(() => provider.PlatformSql.Insert(new PlatformInsert((PlatformTable)999, new Dictionary<string, object?> { ["subject"] = "x" })));
            Assert.Throws<ArgumentException>(() => provider.PlatformSql.Insert(new PlatformInsert(PlatformTable.User, new Dictionary<string, object?> { ["qualified_name"] = "x" })));
            Assert.Throws<ArgumentException>(() => provider.PlatformSql.Insert(new PlatformInsert(PlatformTable.ApprovalDefinition, new Dictionary<string, object?> { ["subject"] = "x" })));
            var id = db.QuerySingle<long>(insert.Sql, insert.Parameters);
            Assert.True(id > 0);
            Assert.Equal("dev:test", db.QuerySingle<string>("SELECT subject FROM karu_user WHERE id=@id", new { id }));
            Assert.Empty(db.Query(query.Sql, query.Parameters));
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }
}
