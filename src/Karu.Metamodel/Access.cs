namespace Karu.Metamodel;

/// <summary>The four standard actions on an entity, each with its own permission list.</summary>
public enum StandardAction { Read, Create, Update, Delete }

/// <summary>An entity's permission lists (role names). An absent entry or list is empty, which allows no one.</summary>
public sealed record EntityPermissions(
    IReadOnlyList<string> Read, IReadOnlyList<string> Create, IReadOnlyList<string> Update, IReadOnlyList<string> Delete)
{
    /// <summary>No role may do anything.</summary>
    public static EntityPermissions None { get; } = new([], [], [], []);

    public IReadOnlyList<string> For(StandardAction action) => action switch
    {
        StandardAction.Read => Read,
        StandardAction.Create => Create,
        StandardAction.Update => Update,
        StandardAction.Delete => Delete,
        _ => throw new ArgumentOutOfRangeException(nameof(action)),
    };
}

/// <summary>Who is calling: the signed-in user's name and roles. <see cref="Unrestricted"/> bypasses ordinary
/// permissions, never the platform-only System boundary.</summary>
public sealed record Caller(string? Name, IReadOnlySet<string> Roles)
{
    /// <summary>The caller used for anonymous no-role requests and by <c>karu ui</c> without <c>--user</c>: no name, no
    /// roles, and ordinary <see cref="Access"/> checks return true, even when the model declares roles.
    /// System commands remain denied; this caller is neither a persisted actor nor trusted platform authority.</summary>
    public static Caller Unrestricted { get; } = new(null, new HashSet<string>()) { IsUnrestricted = true };

    /// <summary>The persisted subject of an authenticated caller (<c>dev:name</c> or <c>oidc:iss|sub</c>), null otherwise. It
    /// identifies the platform user and is not part of any permission decision.</summary>
    public string? Subject { get; init; }

    /// <summary>True only for <see cref="Unrestricted"/>.</summary>
    public bool IsUnrestricted { get; private init; }

    /// <summary>True when one of the caller's roles is in <paramref name="roles"/>.</summary>
    public bool HasAnyRole(IEnumerable<string> roles) => roles.Any(Roles.Contains);
}

/// <summary>The one place that decides what a caller may do (design D4): deny by default when the model declares
/// roles, ordinary actions allowed when it declares none. System commands are always denied to external callers,
/// before either bypass. Enforcement, metadata, per-record actions and CLI previews all call it.</summary>
public static class Access
{
    /// <summary>True when the caller may run <paramref name="action"/> on <paramref name="entity"/>: access checks are
    /// off, the caller is <see cref="Caller.Unrestricted"/>, or one of its roles is in the entity's list.</summary>
    public static bool Allows(AppModel model, EntityDef entity, StandardAction action, Caller caller) =>
        !model.AccessChecks || caller.IsUnrestricted || caller.HasAnyRole(entity.Permissions.For(action));

    /// <summary>True when the caller may run <paramref name="query"/>: access checks are off, the caller is
    /// <see cref="Caller.Unrestricted"/>, or one of its roles is in the query's roles. Only models with roles can
    /// declare sql queries.</summary>
    public static bool Allows(AppModel model, SqlQueryDef query, Caller caller) =>
        !model.AccessChecks || caller.IsUnrestricted || caller.HasAnyRole(query.Roles);

    /// <summary>True when the caller may run <paramref name="command"/>. A <c>kind</c> command uses its entity's list
    /// of that kind; an ordinary custom command uses its own list. System-only commands are never user actions,
    /// regardless of roles, name, no-role mode or <see cref="Caller.Unrestricted"/>.</summary>
    public static bool Allows(AppModel model, CommandDef command, Caller caller)
    {
        // The resolved flag is authoritative; also fail closed for code-built commands with the reserved token.
        // This is an external-user decision: neither Unrestricted nor a caller named/roled System is platform authority.
        // Trusted completion execution is owned by the internal transaction scope, never a public Caller bypass.
        if (command.SystemOnly || (command.Kind == CommandKind.Custom && command.Roles.Count == 1 && command.Roles[0] == "System")) return false;
        if (!model.AccessChecks || caller.IsUnrestricted) return true;
        if (command.Kind == CommandKind.Custom) return caller.HasAnyRole(command.Roles);
        var entity = model.FindEntity(command.Entity)
            ?? throw new ArgumentException($"Command {command.Name} runs on {command.Entity}, which the model does not hold", nameof(command));
        return Allows(model, entity, ActionOf(command.Kind), caller);
    }

    /// <summary>The entity's explicit command of <paramref name="kind"/> (e.g. DeleteOrder), or null when the
    /// built-in standard command applies. Searches the commands of every feature.</summary>
    public static CommandDef? ExplicitCommand(AppModel model, EntityDef entity, CommandKind kind)
    {
        if (kind == CommandKind.Custom) throw new ArgumentException("custom commands are not standard commands", nameof(kind));
        return model.Commands.FirstOrDefault(c => c.Kind == kind && c.Entity == entity.QualifiedName);
    }

    /// <summary>The standard action of a <c>kind</c> command.</summary>
    public static StandardAction ActionOf(CommandKind kind) => kind switch
    {
        CommandKind.Create => StandardAction.Create,
        CommandKind.Update => StandardAction.Update,
        CommandKind.Delete => StandardAction.Delete,
        _ => throw new ArgumentException("a custom command has no standard action", nameof(kind)),
    };
}
