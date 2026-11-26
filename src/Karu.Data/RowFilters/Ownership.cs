using Karu.Data.Jobs;
using Karu.Metamodel;

namespace Karu.Data.RowFilters;

/// <summary>The ownership condition of an entity for a caller (add-record-ownership design D2, D3): which records of an
/// entity with <see cref="EntityDef.Ownership"/> the caller owns.</summary>
public static class Ownership
{
    /// <summary>Matches no record: ids are never null.</summary>
    static readonly ConditionDef Nothing = new CondCompare("id", CondOp.IsNull, null);

    /// <summary>The caller's identity as an owner value: the persisted subject, else the user name; null for none.</summary>
    public static string? Identity(Caller caller) => caller.Subject ?? caller.Name;

    /// <summary>
    /// The condition that narrows <paramref name="entity"/> to the records <paramref name="caller"/> owns: null when the
    /// entity has no ownership, for a caller with one of its staff roles, and for the platform job caller;
    /// <c>owner eq identity</c> (or <c>via.owner eq identity</c>) for a caller with an identity; a condition that matches
    /// nothing for a caller without one.
    /// </summary>
    /// <exception cref="InvalidOperationException">The via reference does not reach an entity with an owner field (the
    /// model rules prevent this).</exception>
    public static ConditionDef? For(AppModel model, EntityDef entity, Caller caller)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(caller);
        if (entity.Ownership is not { } ownership) return null;
        var (path, owned) = ownership.Via is { } via ? Through(model, entity, via) : (ownership.Field!, ownership);
        // The job caller is the platform; a role claim named System never is (it is not an application role).
        if (ReferenceEquals(caller, PlatformJobContext.JobCaller) || caller.HasAnyRole(owned.Staff)) return null;
        return Identity(caller) is { } identity ? new CondCompare(path, CondOp.Eq, identity) : Nothing;
    }

    static (string Path, OwnershipDef Owned) Through(AppModel model, EntityDef entity, string via)
    {
        var reference = entity.Field(via) ?? throw new InvalidOperationException($"{entity.QualifiedName} has no field '{via}'.");
        var target = model.FindEntity(reference.Target!.QualifiedName);
        if (target?.Ownership is not { Field: { } field } owned)
            throw new InvalidOperationException($"{entity.QualifiedName} is owned via '{via}', but {reference.Target.QualifiedName} has no owner field.");
        return (via + "." + field, owned);
    }
}
