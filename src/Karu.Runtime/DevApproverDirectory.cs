using Karu.Data.Platform;
using Karu.Metamodel.Infra;

namespace Karu.Runtime;

/// <summary>Roles are read from the running configuration, never copied into karu_user or trusted from cookies.</summary>
public sealed class DevApproverDirectory : IApproverDirectory
{
    private readonly IReadOnlyList<ApproverIdentity> _users;

    public DevApproverDirectory(IdentityDef? identity) => _users = Array.AsReadOnly((identity?.DevUsers ?? [])
        .Select(user => new ApproverIdentity(SubjectFor(user.Name), user.Name, user.Roles)).ToArray());

    public static string SubjectFor(string exactName) => "dev:" + exactName;
    public ApproverIdentity? Find(string subject) => _users.FirstOrDefault(user => StringComparer.Ordinal.Equals(user.Subject, subject));
    public IReadOnlyList<ApproverIdentity> ForRole(string role) => Array.AsReadOnly(_users.Where(user => user.Roles.Contains(role, StringComparer.Ordinal)).ToArray());
    public bool HasRole(string subject, string role) => Find(subject)?.Roles.Contains(role, StringComparer.Ordinal) == true;
}
