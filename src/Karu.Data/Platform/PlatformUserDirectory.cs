using System.Data.Common;
using Karu.Data.Dialect;

namespace Karu.Data.Platform;

/// <summary>Approver directory over the stored sign-in data: a subject exists when its karu_user row does, its roles are the
/// ones stored at its last sign-in. The overloads with a connection read in the caller's transaction; the connection-less
/// ones open their own connection.</summary>
public sealed class PlatformUserDirectory(IDialectProvider provider, PlatformUserStore users) : IApproverDirectory
{
    public ApproverIdentity? Find(string subject)
    {
        using var connection = provider.Connections.Open();
        return Find(subject, connection, null);
    }

    public ApproverIdentity? Find(string subject, DbConnection connection, DbTransaction? transaction)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return users.Find(subject, connection, transaction) is { } user ? Identity(user, connection, transaction) : null;
    }

    public IReadOnlyList<ApproverIdentity> ForRole(string role)
    {
        using var connection = provider.Connections.Open();
        return ForRole(role, connection, null);
    }

    public IReadOnlyList<ApproverIdentity> ForRole(string role, DbConnection connection, DbTransaction? transaction)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return Array.AsReadOnly(users.UsersWithRole(role, connection, transaction)
            .Select(user => Identity(user, connection, transaction)).ToArray());
    }

    public bool HasRole(string subject, string role) => Find(subject)?.Roles.Contains(role, StringComparer.Ordinal) == true;

    private ApproverIdentity Identity(PlatformUser user, DbConnection connection, DbTransaction? transaction) =>
        new(user.Subject, user.DisplayName, users.RolesOf(user.Id, connection, transaction));
}
