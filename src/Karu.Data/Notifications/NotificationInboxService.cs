using System.Data.Common;
using Karu.Data.Approvals;
using Karu.Data.Dialect;
using Karu.Data.Platform;
using Karu.Data.Records;
using Karu.Metamodel;

namespace Karu.Data.Notifications;

/// <summary>One notification of the inbox. <paramref name="Text"/> is the stored text, never re-rendered. <paramref name="Entity"/>,
/// <paramref name="RecordId"/> and <paramref name="DetailPage"/> describe the record link (Entity null: no link; RecordId is the key in
/// the entity's JSON id form, a number for an integer key and a string otherwise, and the stored key text when the entity is gone; DetailPage null: the
/// entity is gone from the model, is a child entity, or the caller may not read it now).</summary>
public sealed record NotificationInboxItem(long Id, string Definition, string Key, string Text, DateTime CreatedAt, DateTime? ReadAt,
    string? Entity, object? RecordId, string? DetailPage);

/// <summary><paramref name="Unread"/> counts every unread notification of the caller, not only those on the page.</summary>
public sealed record NotificationInboxPage(IReadOnlyList<NotificationInboxItem> Items, long Total, long Unread, int Page, int Size);

/// <summary>The caller's own notifications (design D11). Authentication is that of <see cref="ApprovalPendingService"/>: a signed-in
/// caller whose subject is configured and persisted, else <see cref="ApprovalDecisionException"/> with
/// <see cref="ApprovalDecisionError.Unauthenticated"/>. Every query filters by the authenticated user's id; another user's row is
/// indistinguishable from an unknown one. Reads use one read snapshot. Writes run in their own short transaction, outside the root
/// write gate (they touch no model record): on SQLite the transaction starts with its UPDATE (a write lock taken by the first
/// statement cannot fail as a read-to-write upgrade), on PostgreSQL a plain transaction never takes the advisory gate.</summary>
public sealed class NotificationInboxService(IDialectProvider dialect, AppModel model, ApprovalRuntimeContext runtime, TimeProvider? time = null)
{
    private readonly NotificationStore _store = new(dialect);
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    /// <summary>Authenticates before any parameter is parsed.</summary>
    public PlatformUser Authenticate(Caller caller) => Read(caller, (_, actor, _) => actor);

    /// <summary>One page, newest first. Page is at least 1 and size 1 to 100 (else <see cref="ArgumentOutOfRangeException"/>).</summary>
    public NotificationInboxPage List(Caller caller, int page = 1, int size = 25) => Read(caller, (scope, actor, current) =>
    {
        if (page < 1 || size is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(page));
        var rows = _store.List(scope.Connection, scope.Transaction, actor.Id, page, size);
        var total = _store.Count(scope.Connection, scope.Transaction, actor.Id);
        var unread = _store.Unread(scope.Connection, scope.Transaction, actor.Id);
        return new NotificationInboxPage(Array.AsReadOnly(rows.Select(row => Item(row, current)).ToArray()), total, unread, page, size);
    });

    public long Unread(Caller caller) => Read(caller, (scope, actor, _) => _store.Unread(scope.Connection, scope.Transaction, actor.Id));

    /// <summary>Marks one of the caller's notifications read; the first read time is kept on repeat. Null for an unknown id or
    /// another user's (nothing changes).</summary>
    public NotificationInboxMark? MarkRead(Caller caller, long id) => Write(caller, (connection, transaction, actor) =>
        _store.MarkRead(connection, transaction, id, actor.Id, _time.GetUtcNow().UtcDateTime) is { ReadAt: { } at } row
            ? new NotificationInboxMark(row.Id, at) : null);

    /// <summary>Marks every unread notification of the caller read; returns how many changed.</summary>
    public int MarkAllRead(Caller caller) => Write(caller, (connection, transaction, actor) =>
        _store.MarkAllRead(connection, transaction, actor.Id, _time.GetUtcNow().UtcDateTime));

    private NotificationInboxItem Item(NotificationRow row, Caller current)
    {
        var entity = row.Entity is null ? null : model.FindEntity(row.Entity);
        var page = entity is { IsChild: false } && Access.Allows(model, entity, StandardAction.Read, current) ? $"{entity.Name}Detail" : null;
        return new NotificationInboxItem(row.Id, row.Definition, row.MessageKey, row.MessageText, row.CreatedAt, row.ReadAt,
            row.Entity, LinkedId(row, entity), page);
    }

    private static object? LinkedId(NotificationRow row, EntityDef? entity)
    {
        if (row.RecordId is not { } key) return null;
        if (entity is null) return key.Text;
        return KeyValues.ToJson(ApprovalStorage.Typed(entity, key));
    }

    private T Read<T>(Caller caller, Func<SaveScope, PlatformUser, Caller, T> read)
    {
        if (caller.IsUnrestricted || caller.Name is null) throw new ApprovalDecisionException(ApprovalDecisionError.Unauthenticated);
        try
        {
            using var connection = dialect.Connections.Open();
            using var transaction = dialect.BeginReadTransaction(connection);
            var scope = runtime.Scope(connection, transaction, caller, new SavePipeline(dialect, model));
            if (scope.InitiatingActor is not { } actor) throw new ApprovalDecisionException(ApprovalDecisionError.Unauthenticated);
            // The roles now, from the directory, decide the link (a role removed since sign-in stops it).
            var identity = runtime.Directory.Find(actor.Subject, scope.Connection, scope.Transaction) ?? throw new ApprovalDecisionException(ApprovalDecisionError.Unauthenticated);
            return read(scope, actor, new Caller(caller.Name, identity.Roles.ToHashSet(StringComparer.Ordinal)));
        }
        catch (DbException error) { throw new ApprovalFailedException(error); }
    }

    private T Write<T>(Caller caller, Func<DbConnection, DbTransaction, PlatformUser, T> write)
    {
        var actor = Authenticate(caller);
        try
        {
            using var connection = dialect.Connections.Open();
            using var transaction = connection.BeginTransaction();
            var result = write(connection, transaction, actor);
            transaction.Commit();
            return result;
        }
        catch (DbException error) { throw new ApprovalFailedException(error); }
    }
}

/// <summary>The answer of a mark-read: the notification id and its (first) read time, UTC.</summary>
public sealed record NotificationInboxMark(long Id, DateTime ReadAt);
