namespace Karu.Data.Platform;

/// <summary>Current configured identity, not a persisted user or an assignment snapshot. Subjects/roles are ordinal.</summary>
public sealed record ApproverIdentity(string Subject, string DisplayName, IReadOnlyList<string> Roles)
{
    private readonly IReadOnlyList<string> _roles = Array.AsReadOnly(Roles.ToArray());
    public IReadOnlyList<string> Roles { get => _roles; init => _roles = Array.AsReadOnly(value.ToArray()); }
}

/// <summary>Runtime-owned identity adapter. This boundary knows no identity configuration or HTTP types.
/// Enumeration never provisions users; join to PlatformUserStore in the active transaction before assigning.</summary>
public interface IApproverDirectory
{
    ApproverIdentity? Find(string subject);
    IReadOnlyList<ApproverIdentity> ForRole(string role);
    bool HasRole(string subject, string role);
}
