using Karu.Data.Jobs;
using Karu.Data.Records;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using SdkKind = Karu.Extensions.Sdk.ContractKind;

namespace Karu.Data.RowFilters;

/// <summary>
/// Asks an entity's row filter contract which live records a caller may see (add-conditions-audit-row-filter D8). No
/// caching: every call to <see cref="For"/> invokes the contract once.
/// </summary>
public sealed class RowFilterSource
{
    private readonly AppModel _model;
    private readonly IExtensionInvoker? _invoker;

    /// <param name="model">The model, to resolve reference paths in the returned condition.</param>
    /// <param name="invoker">The extension invoker; may be null for a model without row filters.</param>
    public RowFilterSource(AppModel model, IExtensionInvoker? invoker)
    {
        ArgumentNullException.ThrowIfNull(model);
        _model = model;
        _invoker = invoker;
    }

    /// <summary>
    /// The condition that narrows <paramref name="entity"/> for <paramref name="caller"/>, or null for no restriction: the
    /// entity's ownership condition (<see cref="Ownership.For"/>, add-record-ownership D3) ANDed with its row filter's (the
    /// contract's result, or the condition of its YAML <see cref="EntityDef.RowFilterWhere"/> unless the caller has one of its staff
    /// roles or is the platform job caller; no contract is invoked then, so no invoker is needed).
    /// The ownership alone, without invoking anything, when the entity declares no <see cref="EntityDef.RowFilter"/>. The contract receives
    /// the caller's name (null for none) and roles (none for <see cref="Caller.Unrestricted"/>, which is still filtered).
    /// </summary>
    /// <exception cref="ExtensionFailedException">No invoker was given, the contract failed or returned something other
    /// than a row filter result, or its condition is invalid for the entity (unknown or computed-not-stored field,
    /// <c>deletedAt</c>, an operator or value that does not fit the field). Never silently unfiltered.</exception>
    public ConditionDef? For(EntityDef entity, Caller caller)
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(caller);
        var owned = Ownership.For(_model, entity, caller);
        if (entity.RowFilterWhere is { } yaml)
        {
            // A YAML filter (add-yaml-row-filters D2): checked at load, so nothing is invoked and nothing can fail here. The
            // platform job caller is not filtered; a role claim named System is not the platform (as in Ownership.For).
            if (ReferenceEquals(caller, PlatformJobContext.JobCaller) || caller.HasAnyRole(yaml.Staff)) return owned;
            return owned is null ? yaml.Condition : new CondAll([owned, yaml.Condition]);
        }
        if (entity.RowFilter is not { } contract) return owned;

        var invoker = _invoker ?? throw new ExtensionFailedException(contract,
            $"Contract '{contract}' failed: {entity.QualifiedName} has a row filter, so the services need an extension invoker (IExtensionInvoker); none was given.");

        var input = caller.IsUnrestricted
            ? new RowFilterInput(contract, entity.QualifiedName, null, [])
            : new RowFilterInput(contract, entity.QualifiedName, caller.Name, caller.Roles, caller.Subject);
        var result = invoker.InvokeAsync(contract, input.ToJson()).GetAwaiter().GetResult();
        if (result.Failure is { } failure) throw new ExtensionFailedException(result.Contract, failure);
        if (result.Kind != SdkKind.RowFilter)
            throw new ExtensionFailedException(contract, $"Contract '{contract}' failed: the invoker returned no row filter result.");
        if (result.Condition is not { } condition) return owned;

        var parsed = RowFilterCondition.Parse(_model, entity, condition);
        if (!parsed.Ok)
            throw new ExtensionFailedException(contract,
                $"Contract '{contract}' failed: its condition is not valid for {entity.QualifiedName}: " +
                string.Join("; ", parsed.Errors.Select(e => e.ToString())));
        return owned is null ? parsed.Condition : new CondAll([owned, parsed.Condition!]);
    }
}
