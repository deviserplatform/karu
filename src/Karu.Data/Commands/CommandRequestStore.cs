using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Dapper;
using Karu.Data.Approvals;
using Karu.Data.Dialect;
using Karu.Data.Platform;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using C = Karu.Data.Platform.PlatformColumn;
using T = Karu.Data.Platform.PlatformTable;
using static Karu.Data.Approvals.ApprovalStorage;

namespace Karu.Data.Commands;

/// <summary>A request to an idempotent command (add-idempotent-commands D2): the record, the command, the key, the
/// caller as a persisted user (null for none) and the hash of the other inputs.</summary>
internal sealed record CommandRequest(string Entity, RecordKey RecordId, string Command, string Key, long? ActorId, string InputHash)
{
    /// <summary>The request of <paramref name="command"/> on record <paramref name="id"/> with the validated
    /// <paramref name="input"/>; null when the command is not idempotent or the key is missing.</summary>
    public static CommandRequest? Of(CommandDef command, RecordKey id, IReadOnlyDictionary<string, object?> input, long? actorId)
    {
        if (command.Idempotent is not { } name || !input.TryGetValue(name, out var value) || value is not string { Length: > 0 } key) return null;
        var others = new JsonObject();
        foreach (var field in command.Input.Where(f => f.Name != name))
            others[field.Name] = BodyJson.ToNode(input.TryGetValue(field.Name, out var v) ? v : null);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(others.ToJsonString()))).ToLowerInvariant();
        return new CommandRequest(command.Entity, id, command.QualifiedName, key, actorId, hash);
    }
}

/// <summary>How a request compares with the stored ones.</summary>
internal enum RequestMatch { New, Replay, Reused }

/// <summary>The stored runs of idempotent commands in <c>karu_command_request</c> (add-idempotent-commands D3, D5), in the
/// caller's transaction. Never commits, never opens a connection.</summary>
internal sealed class CommandRequestStore(IDialectProvider provider)
{
    public RequestMatch Find(DbConnection connection, DbTransaction transaction, CommandRequest request)
    {
        var query = provider.QueryCompiler.Compile(new PlatformQuery(T.CommandRequest, [C.ActorId, C.InputHash], Limit: 1, Conditions:
            [(C.EntityTypeId, EntityType(connection, transaction, request.Entity)), (C.RecordId, ApprovalStorage.KeyText(request.RecordId)),
             (C.CommandName, request.Command), (C.RequestKey, request.Key)]));
        var row = connection.Query(query.Sql, query.Parameters, transaction).Cast<IDictionary<string, object?>>().FirstOrDefault();
        if (row is null) return RequestMatch.New;
        var actor = row["actor_id"] is { } stored ? Convert.ToInt64(stored, System.Globalization.CultureInfo.InvariantCulture) : (long?)null;
        return actor == request.ActorId && row["input_hash"] as string == request.InputHash
            ? RequestMatch.Replay : RequestMatch.Reused;
    }

    public void Record(DbConnection connection, DbTransaction transaction, CommandRequest request, DateTime utcNow) =>
        Insert(provider, connection, transaction, T.CommandRequest, new Dictionary<string, object?>
        {
            ["entity_type_id"] = EntityType(connection, transaction, request.Entity), ["record_key"] = ApprovalStorage.KeyText(request.RecordId),
            ["command_name"] = request.Command, ["request_key"] = request.Key, ["actor_id"] = request.ActorId,
            ["input_hash"] = request.InputHash, ["created_at"] = Timestamp(provider, utcNow),
        });

    private long EntityType(DbConnection connection, DbTransaction transaction, string entity)
    {
        var query = provider.QueryCompiler.Compile(new PlatformQuery(T.EntityType, [C.Id], C.QualifiedName, entity, null, 1));
        return connection.Query<long>(query.Sql, query.Parameters, transaction).Cast<long?>().FirstOrDefault()
            ?? throw new InvalidOperationException($"Entity type '{entity}' is not registered.");
    }
}
