using System.Data.Common;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Platform;

namespace Karu.Data.Sqlite.Tests;

internal sealed class ApprovalRepositoryFixture : IDisposable
{
    private readonly TestSupport.TempDb _db = new();
    public IDialectProvider Provider => _db.Provider;
    public long UserId { get; }
    public long OtherUserId { get; }
    public long EntityId { get; }
    public long DefinitionId { get; }
    public DbConnection Open() => _db.Open();
    public ApprovalRepositoryFixture()
    {
        Provider.RegisterTypeHandlers();
        new PlatformMigrationRunner(Provider.PlatformMigrations).Initialize();
        var users = new PlatformUserStore(Provider);
        UserId = users.Upsert("dev:Manager", "Manager", null).Id;
        OtherUserId = users.Upsert("dev:manager", "manager", null).Id;
        using var connection = Open();
        var entity = Provider.PlatformSql.Insert(new(PlatformTable.EntityType, new Dictionary<string, object?> { ["qualified_name"] = "Catalogue.Product" }));
        EntityId = connection.QuerySingle<long>(entity.Sql, entity.Parameters);
        var definition = Provider.PlatformSql.Insert(new(PlatformTable.ApprovalDefinition, new Dictionary<string, object?> { ["qualified_name"] = "Catalogue.Review", ["entity_type_id"] = EntityId }));
        DefinitionId = connection.QuerySingle<long>(definition.Sql, definition.Parameters);
    }
    public void Dispose() => _db.Dispose();
}
