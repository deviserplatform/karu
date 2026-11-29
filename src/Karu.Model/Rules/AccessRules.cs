using System.Text.RegularExpressions;
using Karu.Metamodel;
using Karu.Model.Diagnostics;
using Karu.Model.Yaml;

namespace Karu.Model.Rules;

/// <summary>Role, permission and identity rules (design D3, D4): permission keys and shapes (KARU810), undeclared roles
/// in permissions and dev users (KARU811), custom commands no role may run (KARU812, a warning, only when roles are
/// declared), invalid System tokens (KARU813), a model with roles but no <c>infra/identity.yaml</c> (KARU706) and duplicate dev users (KARU506).
/// Structural problems are left to the schema check: values of the wrong YAML type and role names that do not match
/// the role pattern are skipped, and an identity file with errors gets no identity rules.</summary>
static class AccessRules
{
    static readonly Regex RoleName = new("^[A-Z][A-Za-z0-9]*$", RegexOptions.CultureInvariant);
    static readonly string[] EntityActions = ["read", "create", "update", "delete"];

    sealed record Roles(IReadOnlyList<string> Declared)
    {
        public bool AccessChecks => Declared.Count > 0;
        public HashSet<string> Set { get; } = Declared.ToHashSet(StringComparer.Ordinal);
    }

    public static void Check(LoadedModel model, List<Diagnostic> diags)
    {
        var roles = DeclaredRoles(model);
        foreach (var role in (((model.Manifest?.Root as YMap)?["roles"] as YSeq)?.Items ?? []).OfType<YScalar>())
            if (role.Value == "System")
                diags.Add(Diagnostic.Error(role, Codes.SystemPermission,
                    "System is a platform permission, not an application role; remove it from app.yaml roles"));
        foreach (var f in model.Features)
            if (f.App?.Root is YMap app) CheckFeature(f.Folder, app, roles, diags);
        CheckIdentity(model, roles, diags);
    }

    static Roles DeclaredRoles(LoadedModel model) =>
        new((((model.Manifest?.Root as YMap)?["roles"] as YSeq)?.Items ?? []).OfType<YScalar>()
            .Select(s => s.Value).Distinct().ToList());

    // ---- permissions ----

    /// <summary>A command as declared: its key, its <c>kind</c> (null for a custom command) and its <c>on</c> text.</summary>
    sealed record CommandSymbol(YScalar Key, string? Kind, string? On);

    static void CheckFeature(string folder, YMap app, Roles roles, List<Diagnostic> diags)
    {
        var entities = ((app["entities"] as YMap)?.Entries ?? []).Select(e => e.Key.Value).Distinct().ToList();
        var queries = ((app["queries"] as YMap)?.Entries ?? []).Select(e => e.Key.Value).ToHashSet();
        var commands = new Dictionary<string, CommandSymbol>();
        foreach (var (key, body) in (app["commands"] as YMap)?.Entries ?? [])
        {
            if (body is not YMap command) continue;   // reported by the schema check
            var kind = command.KeyOf("kind") == null ? null : (command["kind"] as YScalar)?.Value ?? "";
            commands.TryAdd(key.Value, new CommandSymbol(key, kind, (command["on"] as YScalar)?.Value));
        }
        var feature = Naming.PascalCase(folder);
        var permissions = app["permissions"] as YMap;
        foreach (var (key, body) in (app["entities"] as YMap)?.Entries ?? [])
            if (((body as YMap)?["ownership"] as YMap)?["staff"] is YSeq staff)
                CheckRoles(staff, $"the staff roles of the ownership of '{key.Value}'", roles, diags);
        var children = AggregateRules.Collect(feature, app);

        foreach (var (key, value) in permissions?.Entries ?? [])
        {
            var name = key.Value;
            if (entities.Contains(name))
            {
                AggregateRules.Misuse(children, name, key, name, diags);
                if (value is YSeq)
                {
                    diags.Add(Diagnostic.Error(key, Codes.PermissionTarget,
                        $"permissions entry '{name}' is a role list, but '{name}' is an entity, and an entity takes {{ read, create, update, delete }} role lists, e.g. {name}: {{ read: [...], update: [...] }}"));
                    continue;
                }
                if (value is not YMap actions) continue;   // reported by the schema check
                foreach (var action in EntityActions)
                    if (actions[action] is YSeq list) CheckRoles(list, $"the {action} list of '{name}'", roles, diags);
                continue;
            }
            if (commands.TryGetValue(name, out var command))
            {
                if (command.Kind != null)
                {
                    if (command.Kind is not ("create" or "update" or "delete")) continue;   // reported by the schema check
                    var on = command.On ?? "its entity";
                    diags.Add(Diagnostic.Error(key, Codes.PermissionTarget,
                        $"permissions entry '{name}' names a kind: {command.Kind} command, and the explicit {command.Kind} command of '{on}' uses the {command.Kind} entry of '{on}'; remove this entry and list the roles as {on}: {{ {command.Kind}: [...] }}"));
                    continue;
                }
                if (value is YMap)
                {
                    diags.Add(Diagnostic.Error(key, Codes.PermissionTarget,
                        $"permissions entry '{name}' is a {{ read, create, update, delete }} block, but '{name}' is a command, and a command takes a role list, e.g. {name}: [{(roles.AccessChecks ? roles.Declared[0] : "Manager")}]"));
                    continue;
                }
                if (value is YSeq list && !IsSystemOnly(list)) CheckRoles(list, $"the permissions of command '{name}'", roles, diags);
                continue;
            }
            if (queries.Contains(name))
            {
                // A sql query takes a role list of declared roles, never System (design D8); a YAML query takes no entry.
                if ((app["queries"] as YMap)?[name] is YMap body && body["sql"] != null)
                {
                    if (value is YMap)
                        diags.Add(Diagnostic.Error(key, Codes.PermissionTarget,
                            $"permissions entry '{name}' is a {{ read, create, update, delete }} block, but '{name}' is a sql query, and a sql query takes a role list, e.g. {name}: [{(roles.AccessChecks ? roles.Declared[0] : "Manager")}]"));
                    else if (value is YSeq sqlRoles)
                    {
                        foreach (var role in sqlRoles.Items.OfType<YScalar>().Where(r => r.Value == "System"))
                            diags.Add(Diagnostic.Error(role, Codes.SqlPermission,
                                $"System runs no sql queries; list the declared roles that may run '{name}', e.g. {name}: [{(roles.AccessChecks ? roles.Declared[0] : "Manager")}]"));
                        CheckRoles(sqlRoles, $"the permissions of sql query '{name}'", roles, diags, systemReported: true);
                    }
                    continue;
                }
                diags.Add(Diagnostic.Error(key, Codes.PermissionTarget,
                    $"permissions entry '{name}' names a query; permissions name entities and commands, and a query is read with the read list of its source entity"));
                continue;
            }
            var targets = entities.Concat(commands.Where(c => c.Value.Kind == null).Select(c => c.Key)).ToList();
            var s = ReferenceRules.Suggest(name, targets);
            diags.Add(Diagnostic.Error(key, Codes.PermissionTarget,
                $"permissions entry '{name}' names no entity or command of feature '{feature}'" +
                (s != null ? $"; did you mean '{s}'?" : targets.Count > 0 ? $". Entities and commands: {string.Join(", ", targets)}" : "")));
        }

        if (!roles.AccessChecks) return;
        foreach (var (name, command) in commands)
        {
            if (command.Kind != null) continue;
            var entry = permissions?[name];
            if (entry == null)
                diags.Add(Diagnostic.Warning(command.Key, Codes.CommandWithoutRoles,
                    $"no role may run command '{name}': app.yaml declares roles and permissions has no entry '{name}'; add {name}: [<roles>] under permissions"));
            else if (entry is YSeq { Items.Count: 0 })
                diags.Add(Diagnostic.Warning(command.Key, Codes.CommandWithoutRoles,
                    $"no role may run command '{name}': its permissions entry lists no role"));
        }
    }

    /// <summary>KARU811 for every role in <paramref name="list"/> that app.yaml does not declare. Names that do not
    /// match the role pattern are left to the schema check.</summary>
    static void CheckRoles(YSeq list, string where, Roles roles, List<Diagnostic> diags, bool systemReported = false)
    {
        foreach (var role in list.Items.OfType<YScalar>())
        {
            if (role.Value == "System")
            {
                if (!systemReported)
                    diags.Add(Diagnostic.Error(role, Codes.SystemPermission,
                        $"System in {where} is a platform permission, allowed only as the sole permission [System] of a custom command"));
                continue;
            }
            if (!RoleName.IsMatch(role.Value) || roles.Set.Contains(role.Value)) continue;
            string hint;
            if (!roles.AccessChecks) hint = $"; app.yaml declares no roles, so add 'roles: [{role.Value}]' to app.yaml";
            else
            {
                var s = ReferenceRules.Suggest(role.Value, roles.Declared);
                hint = (s != null ? $"; did you mean '{s}'? " : ". ") + $"Declared roles: {string.Join(", ", roles.Declared)}";
            }
            diags.Add(Diagnostic.Error(role, Codes.UndeclaredRole, $"role '{role.Value}' in {where} is not declared in app.yaml{hint}"));
        }
    }

    internal static bool IsSystemOnly(YNode? node) =>
        node is YSeq { Items.Count: 1 } list && list.Items[0] is YScalar { Value: "System" };

    // ---- identity ----

    static void CheckIdentity(LoadedModel model, Roles roles, List<Diagnostic> diags)
    {
        if (model.Identity == null)
        {
            if (roles.AccessChecks)
                diags.Add(Diagnostic.FileError("infra/identity.yaml", Codes.IdentityMissing,
                    $"app.yaml declares roles, so the model needs infra/identity.yaml with the users who may sign in; add it, e.g. devIdentity: {{ users: [ {{ name: admin.dev, roles: [{roles.Declared[0]}] }} ] }}"));
            return;
        }
        var path = model.Identity.Path;
        if (model.Identity.Root is not YMap root || diags.Any(d => d.File == path && d.Severity == Severity.Error)) return;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var user in (((root["devIdentity"] as YMap)?["users"] as YSeq)?.Items ?? []).OfType<YMap>())
        {
            if (user["name"] is not YScalar name) continue;
            if (!seen.Add(name.Value))
                diags.Add(Diagnostic.Error(name, Codes.DuplicateDevUser,
                    $"dev user '{name.Value}' is declared twice in infra/identity.yaml; dev user names must be unique, so rename or remove one"));
            if (user["roles"] is YSeq list) CheckRoles(list, $"dev user '{name.Value}'", roles, diags);
        }
    }
}
