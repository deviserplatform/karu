using System.Data.Common;
using Dapper;
using Karu.Data.Dialect;
using Karu.Data.Notifications;
using Karu.Data.Platform;

namespace Karu.Data.Sqlite.Tests;

/// <summary>A migrated database with two users, an entity type, a notification definition and the inApp and log channels.</summary>
internal sealed class NotificationFixture : IDisposable
{
    private readonly TestSupport.TempDb _db = new();
    public IDialectProvider Provider => _db.Provider;
    public long UserId { get; }
    public long OtherUserId { get; }
    public long EntityTypeId { get; }
    public long DefinitionId { get; }
    public long InAppId { get; }
    public long LogId { get; }
    public NotificationStore Notifications { get; }
    public DeliveryStore Deliveries { get; }
    public DbConnection Open() => _db.Open();

    public NotificationFixture()
    {
        Provider.RegisterTypeHandlers();
        new PlatformMigrationRunner(Provider.PlatformMigrations).Initialize();
        Notifications = new NotificationStore(Provider);
        Deliveries = new DeliveryStore(Provider);
        var users = new PlatformUserStore(Provider);
        UserId = users.Upsert("dev:manager", "Manager", "manager@example.test").Id;
        OtherUserId = users.Upsert("dev:other", "Other", null).Id;
        using var connection = Open();
        long Insert(string table, string column, string value)
        {
            var sql = Provider.PlatformSql.Insert(new(Enum.GetValues<PlatformTable>().Single(t => PlatformNames.Name(t) == table), new Dictionary<string, object?> { [column] = value }));
            return connection.QuerySingle<long>(sql.Sql, sql.Parameters);
        }
        EntityTypeId = Insert("karu_entity_type", "qualified_name", "Catalogue.Product");
        DefinitionId = Insert("karu_notification_definition", "qualified_name", "Catalogue.ProductAwaitsApproval");
        InAppId = Insert("karu_notification_channel", "name", "inApp");
        LogId = Insert("karu_notification_channel", "name", "log");
    }

    /// <summary>Runs the action in one transaction on its own connection and commits it.</summary>
    public T Run<T>(Func<DbConnection, DbTransaction, T> action)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        var result = action(connection, transaction);
        transaction.Commit();
        return result;
    }

    public NewNotification Notification(long recipientId, DateTime? at = null, long? record = 7) =>
        new(DefinitionId, recipientId, record is null ? null : EntityTypeId, record, "catalogue.notifications.productAwaitsApproval",
            "Product NT-1 (Lamp) awaits your approval", at ?? new DateTime(2026, 11, 11, 10, 0, 0, 123, DateTimeKind.Utc));

    public long Add(long recipientId, DateTime? at = null, IReadOnlyList<NewDelivery>? deliveries = null) =>
        Run((c, t) => Notifications.Insert(c, t, Notification(recipientId, at), deliveries ?? []));

    public void SeedIdsAbove32Bits(string table)
    {
        using var connection = Open();
        connection.Execute("INSERT INTO sqlite_sequence(name,seq) VALUES(@table,4294967296)", new { table });
    }

    public void Dispose() => _db.Dispose();
}
