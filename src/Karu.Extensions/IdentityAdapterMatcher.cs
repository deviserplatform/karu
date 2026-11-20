using Karu.Extensions.Sdk;
using Karu.Metamodel.Infra;

namespace Karu.Extensions;

/// <summary>What is wrong between <c>claimMapping</c> and the adapter classes (the loader maps every kind to KARU934).</summary>
public enum IdentityAdapterProblemKind { Missing, Ambiguous, Unusable, Throws }

/// <summary>The <c>claimMapping</c> class cannot be bound, neutral of diagnostic codes and YAML positions;
/// <see cref="Message"/> is the pinned text of add-oidc-sign-in design D4.</summary>
public sealed record IdentityAdapterProblem(string Class, IdentityAdapterProblemKind Kind, string Message);

/// <summary>The outcome of binding: the problem (at most one) and the bound class with the one instance created to prove its
/// constructor; both are null/empty when the provider has no <c>claimMapping</c>, and <see cref="Adapter"/> is null on a problem.</summary>
public sealed record IdentityAdapterMatchResult(IReadOnlyList<IdentityAdapterProblem> Problems, IdentityAdapter? Adapter, string? Project);

/// <summary>
/// Binds <c>claimMapping</c> of <c>infra/identity.yaml</c> to a class of the extension assemblies (add-oidc-sign-in design
/// D4/D5). Candidates are classes deriving from <see cref="IdentityAdapter"/>, found by simple name (as
/// <see cref="JobMatcher"/>): exactly one must exist, be public and non-abstract with a public parameterless constructor
/// that does not throw. The instance created to prove the constructor is returned (one adapter serves every sign-in).
/// </summary>
public static class IdentityAdapterMatcher
{
    /// <param name="requireAll">True: a name no class carries is a problem. False (a project is not built or loadable and may
    /// hold it): the class is left unbound without a problem.</param>
    public static IdentityAdapterMatchResult Match(IdentityDef? identity, IReadOnlyList<ExtensionAssembly> assemblies, bool requireAll = true)
        => Match(identity, assemblies, requireAll, null);

    /// <summary>Reports a successfully constructed adapter to its lifetime owner.</summary>
    public static IdentityAdapterMatchResult Match(IdentityDef? identity, IReadOnlyList<ExtensionAssembly> assemblies, bool requireAll, Action<object>? onCreated, Func<Exception, string>? describeException = null)
    {
        ArgumentNullException.ThrowIfNull(assemblies);
        var name = identity?.Provider?.ClaimMapping;
        if (name is null) return new IdentityAdapterMatchResult([], null, null);

        IdentityAdapterMatchResult Fail(IdentityAdapterProblemKind kind, string message) =>
            new([new IdentityAdapterProblem(name, kind, message)], null, null);

        var byName = assemblies.SelectMany(a => a.Types)
            .Where(t => t.IsClass && !t.ContainsGenericParameters && typeof(IdentityAdapter).IsAssignableFrom(t))
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToLookup(t => t.Name, StringComparer.Ordinal);
        var matches = byName[name].ToArray();
        if (matches.Length == 0)
        {
            if (!requireAll) return new IdentityAdapterMatchResult([], null, null);
            var candidates = byName.Select(g => g.Key).ToArray();
            return Fail(IdentityAdapterProblemKind.Missing,
                $"No class {name} deriving from IdentityAdapter is in the extension projects."
                + (UnknownFieldException.Suggest(name, candidates) is { } suggestion ? $" Did you mean '{suggestion}'?" : ""));
        }
        if (matches.Length > 1)
            return Fail(IdentityAdapterProblemKind.Ambiguous, $"Classes named {name} deriving from IdentityAdapter are in {Places(matches, assemblies)}; keep one.");

        var type = matches[0];
        if (type.IsAbstract || !type.IsVisible || type.GetConstructor(Type.EmptyTypes) is null)
            return Fail(IdentityAdapterProblemKind.Unusable, $"{name} must be public and not abstract, with a public parameterless constructor.");
        IdentityAdapter instance;
        try
        {
            instance = (IdentityAdapter)Activator.CreateInstance(type)!;
        }
        catch (System.Reflection.TargetInvocationException e)
        {
            var inner = e.InnerException ?? e;
            return Fail(IdentityAdapterProblemKind.Throws, $"The constructor of {name} threw {inner.GetType().Name}: {describeException?.Invoke(inner) ?? inner.Message}.");
        }
        onCreated?.Invoke(instance);
        return new IdentityAdapterMatchResult([], instance, assemblies.First(a => a.Types.Contains(type)).Name);
    }

    /// <summary><c>A.Extensions and B.Extensions</c>: the projects holding the classes, or their full names when one project
    /// holds several.</summary>
    static string Places(Type[] matches, IReadOnlyList<ExtensionAssembly> assemblies)
    {
        var projects = matches.Select(t => assemblies.First(a => a.Types.Contains(t)).Name).ToArray();
        var names = projects.Distinct(StringComparer.Ordinal).Count() == projects.Length ? projects : matches.Select(t => t.FullName!).ToArray();
        return string.Join(", ", names[..^1]) + " and " + names[^1];
    }
}
