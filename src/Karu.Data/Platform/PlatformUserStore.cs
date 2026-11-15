using System.Data.Common;
using System.Globalization;
using Dapper;
using Karu.Data.Dialect;

namespace Karu.Data.Platform;

public sealed record PlatformUser(long Id, string Subject, string DisplayName, string? Email, DateTime FirstSeenAt, DateTime LastSeenAt);

/// <summary>Only explicit successful sign-in calls Upsert. Reads never provision, including old-cookie lookup.</summary>
public sealed class PlatformUserStore(IDialectProvider provider, TimeProvider? clock = null)
{
    public PlatformUser Upsert(string subject, string displayName, string? email)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        var now = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        now = new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);
        using var connection = provider.Connections.Open();
        using var transaction = connection.BeginTransaction();
        var sql = provider.PlatformSql.UpsertUser(subject, displayName, email, now);
        connection.QuerySingle<long>(sql.Sql, sql.Parameters, transaction);
        var user = Find(subject, connection, transaction)!;
        transaction.Commit(); // The caller must not issue a cookie until this returns.
        return user;
    }

    /// <summary>Upserts the user and replaces its stored roles with the distinct <paramref name="roles"/> in one transaction
    /// that SignIn opens and commits itself. An empty role or <c>System</c> is refused (ArgumentException)
    /// before any SQL runs; a failure rolls the whole sign-in back.</summary>
    public PlatformUser SignIn(string subject, string displayName, string? email, IReadOnlyList<string> roles)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        ArgumentNullException.ThrowIfNull(roles);
        foreach (var role in roles)
            if (string.IsNullOrEmpty(role) || StringComparer.Ordinal.Equals(role, "System"))
                throw new ArgumentException("A role must be nonempty and never 'System'.", nameof(roles));
        var distinct = roles.Distinct(StringComparer.Ordinal).ToArray();
        var now = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;
        now = new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);
        using var connection = provider.Connections.Open();
        using var transaction = connection.BeginTransaction();
        var upsert = provider.PlatformSql.UpsertUser(subject, displayName, email, now);
        var id = connection.QuerySingle<long>(upsert.Sql, upsert.Parameters, transaction);
        var delete = provider.PlatformSql.DeleteUserRoles(id);
        connection.Execute(delete.Sql, delete.Parameters, transaction);
        foreach (var role in distinct)
        {
            var insert = provider.PlatformSql.InsertUserRole(id, role);
            connection.Execute(insert.Sql, insert.Parameters, transaction);
        }
        var user = Find(subject, connection, transaction)!;
        transaction.Commit(); // The caller must not issue a cookie until this returns.
        return user;
    }

    /// <summary>Stored roles of one user in ordinal order, read in the caller's transaction when given.</summary>
    public IReadOnlyList<string> RolesOf(long userId, DbConnection connection, DbTransaction? transaction = null)
    {
        var query = provider.QueryCompiler.Compile(new PlatformQuery(PlatformTable.UserRole, [PlatformColumn.Role],
            PlatformColumn.UserId, userId));
        return Array.AsReadOnly(connection.Query<string>(query.Sql, query.Parameters, transaction)
            .OrderBy(role => role, StringComparer.Ordinal).ToArray());
    }

    /// <summary>Users holding exactly this role (case-sensitive), ordered by user id, in the caller's transaction when given.</summary>
    public IReadOnlyList<PlatformUser> UsersWithRole(string role, DbConnection connection, DbTransaction? transaction = null)
    {
        ArgumentNullException.ThrowIfNull(role);
        var query = provider.QueryCompiler.Compile(new PlatformQuery(PlatformTable.UserRole, [PlatformColumn.UserId],
            PlatformColumn.Role, role, [(PlatformColumn.UserId, false)]));
        var ids = connection.Query<long>(query.Sql, query.Parameters, transaction).ToArray();
        return Array.AsReadOnly(ids.Select(id => FindById(id, connection, transaction)).OfType<PlatformUser>().ToArray());
    }

    private PlatformUser? FindById(long id, DbConnection connection, DbTransaction? transaction)
    {
        var query = provider.QueryCompiler.Compile(new PlatformQuery(PlatformTable.User,
            [PlatformColumn.Id, PlatformColumn.Subject, PlatformColumn.DisplayName, PlatformColumn.Email, PlatformColumn.FirstSeenAt, PlatformColumn.LastSeenAt],
            PlatformColumn.Id, id));
        var row = connection.QuerySingleOrDefault(query.Sql, query.Parameters, transaction);
        return row is null ? null : new PlatformUser((long)row.id, (string)row.subject, (string)row.display_name,
            (string?)row.email, ReadUtc((object)row.first_seen_at), ReadUtc((object)row.last_seen_at));
    }

    public PlatformUser? Find(string subject)
    {
        using var connection = provider.Connections.Open();
        return Find(subject, connection);
    }

    /// <summary>Uses the caller's active transaction for eligibility; never opens or commits another unit of work.</summary>
    public PlatformUser? Find(string subject, DbConnection connection, DbTransaction? transaction = null)
    {
        var query = provider.QueryCompiler.Compile(new PlatformQuery(PlatformTable.User,
            [PlatformColumn.Id, PlatformColumn.Subject, PlatformColumn.DisplayName, PlatformColumn.Email, PlatformColumn.FirstSeenAt, PlatformColumn.LastSeenAt],
            PlatformColumn.Subject, subject));
        // Read native values, not Query< DateTime >: SQLite's Dapper handler is process-wide.
        var row = connection.QuerySingleOrDefault(query.Sql, query.Parameters, transaction);
        return row is null ? null : new PlatformUser((long)row.id, (string)row.subject, (string)row.display_name,
            (string?)row.email, ReadUtc((object)row.first_seen_at), ReadUtc((object)row.last_seen_at));
    }

    /// <summary>Snapshot candidates from current configuration, intersected with durable sign-ins in this transaction.
    /// Persisted-but-removed users and configured-but-unsigned-in users cannot be assigned.</summary>
    public IReadOnlyList<PlatformUser> ForRole(string role, IApproverDirectory directory, DbConnection connection, DbTransaction transaction) =>
        Array.AsReadOnly(directory.ForRole(role, connection, transaction).Select(identity => identity.Subject).Distinct(StringComparer.Ordinal)
            .Select(subject => Find(subject, connection, transaction)).OfType<PlatformUser>().ToArray());

    private static DateTime ReadUtc(object value) => value switch
    {
        DateTime date => DateTime.SpecifyKind(date, DateTimeKind.Utc),
        DateTimeOffset date => date.UtcDateTime,
        string text => DateTime.ParseExact(text, "yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal),
        _ => throw new InvalidOperationException("Unsupported platform timestamp storage value.")
    };
}
