using System.Data.Common;
using Dapper;
using Karu.Data.Dialect;
using Karu.Metamodel;
using Karu.Metamodel.Infra;

namespace Karu.Data.Platform;

/// <summary>A fail-closed startup conflict. Histories must never be merged or rebound.</summary>
public sealed class RegistryConflictException(string name)
    : InvalidOperationException($"Registry '{name}' conflicts with its previous identity.")
{
    public string Code => "registryConflict";
    public string RegistryName { get; } = name;
}

/// <summary>Runs only in the migration runner's locked transaction; never deletes historical identities.</summary>
public sealed class PlatformRegistrySynchronizer(IDialectProvider provider)
{
    /// <param name="channels">The channel names of the notification binding; null registers the implicit <c>inApp</c> channel.</param>
    public void Synchronize(AppModel model, DbConnection connection, DbTransaction transaction, IReadOnlyList<string>? channels = null)
    {
        foreach (var entity in model.Entities)
            SynchronizeName(PlatformTable.EntityType, entity.QualifiedName, Qualify(entity.Feature, entity.RenamedFrom), null, connection, transaction);
        foreach (var definition in model.Approvals)
        {
            var entity = Find(PlatformTable.EntityType, definition.Entity, connection, transaction)
                ?? throw new InvalidOperationException($"Approval '{definition.QualifiedName}' has no registered entity.");
            SynchronizeName(PlatformTable.ApprovalDefinition, definition.QualifiedName, Qualify(definition.Feature, definition.RenamedFrom), entity.Id, connection, transaction);
        }
        foreach (var rule in model.Notifications)
            SynchronizeName(PlatformTable.NotificationDefinition, rule.QualifiedName, Qualify(rule.Feature, rule.RenamedFrom), null, connection, transaction);
        // Channels are never renamed or deleted: a name is its identity.
        foreach (var name in channels ?? NotificationBindingDef.Default.Channels.Select(c => c.Name).ToArray())
            if (Find(PlatformTable.NotificationChannel, name, connection, transaction) is null)
            {
                var sql = provider.PlatformSql.Insert(new(TableName(PlatformTable.NotificationChannel), new Dictionary<string, object?> { ["name"] = name }));
                connection.QuerySingle<long>(sql.Sql, sql.Parameters, transaction);
            }
    }

    private void SynchronizeName(PlatformTable table, string name, string? oldName, long? entityId, DbConnection connection, DbTransaction transaction)
    {
        var current = Find(table, name, connection, transaction);
        var previous = oldName is null ? null : Find(table, oldName, connection, transaction);
        if (current is not null && previous is not null && current.Id != previous.Id)
            throw new RegistryConflictException(name);
        // Even a definition with no requests must not be rebound: its durable identity includes its entity.
        if (entityId is not null && (current ?? previous) is { } existing && existing.EntityTypeId != entityId)
            throw new RegistryConflictException(name);
        if (current is null && previous is not null)
        {
            var rename = provider.PlatformSql.RenameRegistry(table, previous.Id, name);
            connection.Execute(rename.Sql, rename.Parameters, transaction);
        }
        else if (current is null)
        {
            var values = new Dictionary<string, object?> { ["qualified_name"] = name };
            if (entityId is not null) values["entity_type_id"] = entityId;
            var sql = provider.PlatformSql.Insert(new(TableName(table), values));
            connection.QuerySingle<long>(sql.Sql, sql.Parameters, transaction);
        }
    }

    private RegistryEntry? Find(PlatformTable table, string name, DbConnection connection, DbTransaction transaction)
    {
        PlatformColumn[] columns = table switch
        {
            PlatformTable.ApprovalDefinition => [PlatformColumn.Id, PlatformColumn.EntityTypeId],
            PlatformTable.EntityType or PlatformTable.NotificationDefinition or PlatformTable.NotificationChannel => [PlatformColumn.Id],
            _ => throw NotRegistry(table),
        };
        var key = table == PlatformTable.NotificationChannel ? PlatformColumn.Name : PlatformColumn.QualifiedName;
        var query = provider.QueryCompiler.Compile(new PlatformQuery(table, columns, key, name));
        var row = connection.QuerySingleOrDefault(query.Sql, query.Parameters, transaction);
        return row is null ? null : new RegistryEntry((long)row.id, table == PlatformTable.ApprovalDefinition ? (long)row.entity_type_id : null);
    }

    private static string TableName(PlatformTable table) => table switch
    {
        PlatformTable.EntityType => "karu_entity_type",
        PlatformTable.ApprovalDefinition => "karu_approval_definition",
        PlatformTable.NotificationDefinition => "karu_notification_definition",
        PlatformTable.NotificationChannel => "karu_notification_channel",
        _ => throw NotRegistry(table),
    };

    private static ArgumentException NotRegistry(PlatformTable table) => new($"Table {table} is not a registry table.", nameof(table));

    private static string? Qualify(string feature, string? name) => name is null || name.Contains('.') ? name : $"{Naming.PascalCase(feature)}.{name}";
    private sealed record RegistryEntry(long Id, long? EntityTypeId);
}
