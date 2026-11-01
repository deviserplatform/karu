namespace Karu.Metamodel.Infra;

/// <summary>The identity of a model, built from <c>infra/identity.yaml</c>. Part of the infrastructure model and kept
/// apart from <see cref="AppModel"/> like the UI overrides: the application model never references it.</summary>
/// <param name="DevUsers">The development users of <c>devIdentity</c>, in file order.</param>
public sealed record IdentityDef(IReadOnlyList<DevUserDef> DevUsers)
{
    /// <summary>The dev user with this name, or null.</summary>
    public DevUserDef? FindDevUser(string name) => DevUsers.FirstOrDefault(u => u.Name == name);
}

/// <summary>A development user that a developer can pick in Development.</summary>
/// <param name="Name">User name, e.g. sales.dev.</param>
/// <param name="Roles">Roles of the user, in file order.</param>
public sealed record DevUserDef(string Name, IReadOnlyList<string> Roles);
