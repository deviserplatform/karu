using Karu.Data.Platform;
using Karu.Metamodel;
using Karu.Metamodel.Infra;
using Karu.Model.Scenarios;

namespace Karu.Scenarios;

/// <summary>Every actor is persisted by SignIn. No System, anonymous or unrestricted execution actor is fabricated.</summary>
public sealed record ScenarioIdentity(string Name, string Subject, IReadOnlyList<string> Roles, long UserId)
{
    public Caller Caller => new(Name, Roles.ToHashSet(StringComparer.Ordinal)) { Subject = Subject };
    public static string DevSubject(string name) => "dev:" + name;
    public static string RoleSubject(string role) => "scenario:role:" + role;
    public static string RoleName(string role) => "scenario-role:" + role;

    internal static IReadOnlyList<ScenarioIdentity> Provision(AppModel model, IdentityDef? configured, ScenarioCase scenario, PlatformUserStore users)
    {
        var actors = new List<ScenarioIdentity>();
        foreach (var user in configured?.DevUsers ?? []) Add(user.Name, DevSubject(user.Name), user.Roles);
        foreach (var role in scenario.Steps.Select(s => s.Identity.Role?.Text).OfType<string>().Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            if (role == "System" || !model.Roles.Contains(role, StringComparer.Ordinal))
                throw new ScenarioFailure(ScenarioPhase.Setup, new(ScenarioLocation.At(scenario.Source), "an ordinary declared role", "Scenario actor role is invalid."));
            Add(RoleName(role), RoleSubject(role), [role]);
        }
        return Array.AsReadOnly(actors.ToArray());

        void Add(string name, string subject, IReadOnlyList<string> roles)
        {
            var stored = users.SignIn(subject, name, null, roles);
            actors.Add(new ScenarioIdentity(name, subject, Array.AsReadOnly(roles.ToArray()), stored.Id));
        }
    }
}
