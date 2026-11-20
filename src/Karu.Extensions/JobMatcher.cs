using Karu.Extensions.Sdk;
using Karu.Metamodel.Infra;

namespace Karu.Extensions;

/// <summary>What is wrong between a job contract and the job classes (the loader maps every kind to KARU933).</summary>
public enum JobProblemKind { Missing, Ambiguous, Unusable, Throws }

/// <summary>One job contract that cannot be bound, neutral of diagnostic codes and YAML positions; <see cref="Message"/>
/// is the pinned text of add-jobs-and-escalation design D4.</summary>
public sealed record JobProblem(string Contract, JobProblemKind Kind, string Message);

/// <summary>A job contract bound to its class. <see cref="Type"/> comes from the extension assembly's load context and can
/// create instances later (<c>Activator.CreateInstance(Type)</c>: a new instance per run).</summary>
public sealed record BoundJob(string Contract, Type Type, string Project);

/// <summary>The outcome of binding: every problem in contract order, and the bound jobs by contract name (only contracts
/// without a problem).</summary>
public sealed record JobMatchResult(IReadOnlyList<JobProblem> Problems, IReadOnlyDictionary<string, BoundJob> Bound);

/// <summary>
/// Binds the job contracts of <c>infra/jobs.yaml</c> to classes of the extension assemblies (add-jobs-and-escalation design
/// D6). Candidates are classes deriving from <see cref="ScheduledJob"/>, found by simple name (as
/// <see cref="ChannelMatcher"/>): exactly one must exist, be public and non-abstract with a public parameterless
/// constructor that does not throw. One instance is created to prove the constructor and discarded; the runtime creates a
/// new instance per run.
/// </summary>
public static class JobMatcher
{
    /// <param name="requireAll">True: a contract no class names is a problem. False (a project is not built or loadable and
    /// may hold it): such contracts are left unbound without a problem.</param>
    public static JobMatchResult Match(JobBindingDef jobs, IReadOnlyList<ExtensionAssembly> assemblies, bool requireAll = true)
        => Match(jobs, assemblies, requireAll, null);

    /// <summary>Reports constructor-validation instances to their lifetime owner without executing the jobs.</summary>
    public static JobMatchResult Match(JobBindingDef jobs, IReadOnlyList<ExtensionAssembly> assemblies, bool requireAll, Action<object>? onCreated, Func<Exception, string>? describeException = null)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        ArgumentNullException.ThrowIfNull(assemblies);
        var problems = new List<JobProblem>();
        var bound = new Dictionary<string, BoundJob>(StringComparer.Ordinal);
        if (jobs.Contracts.Count == 0) return new JobMatchResult(problems, bound);

        var byName = assemblies.SelectMany(a => a.Types)
            .Where(t => t.IsClass && !t.ContainsGenericParameters && typeof(ScheduledJob).IsAssignableFrom(t))
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToLookup(t => t.Name, StringComparer.Ordinal);
        var candidates = byName.Select(g => g.Key).ToArray();

        foreach (var contract in jobs.Contracts)
        {
            var name = contract.Name;
            JobProblem Problem(JobProblemKind kind, string message) => new(name, kind, message);
            var matches = byName[name].ToArray();
            if (matches.Length == 0)
            {
                if (requireAll)
                    problems.Add(Problem(JobProblemKind.Missing,
                        $"No class '{name}' deriving from ScheduledJob was found in the extension projects"
                        + (UnknownFieldException.Suggest(name, candidates) is { } suggestion ? $" (did you mean '{suggestion}'?)." : ".")));
                continue;
            }
            if (matches.Length > 1)
            {
                problems.Add(Problem(JobProblemKind.Ambiguous, $"'{name}' is found in {Places(matches, assemblies)}; rename one."));
                continue;
            }
            var type = matches[0];
            if (type.IsAbstract || !type.IsVisible || type.GetConstructor(Type.EmptyTypes) is null)
            {
                problems.Add(Problem(JobProblemKind.Unusable, $"{name} must be a public, non-abstract class with a public parameterless constructor."));
                continue;
            }
            object instance;
            try { instance = Activator.CreateInstance(type)!; }
            catch (System.Reflection.TargetInvocationException e)
            {
                var cause = e.InnerException ?? e;
                problems.Add(Problem(JobProblemKind.Throws, $"{name} could not be created: {describeException?.Invoke(cause) ?? cause.Message}"));
                continue;
            }
            onCreated?.Invoke(instance);
            bound.Add(name, new BoundJob(name, type, assemblies.First(a => a.Types.Contains(type)).Name));
        }
        return new JobMatchResult(problems, bound);
    }

    /// <summary>D4: <c>Catalogue.Extensions and Customers.Extensions</c>: the projects holding the classes, or their full
    /// names when one project holds several.</summary>
    static string Places(Type[] matches, IReadOnlyList<ExtensionAssembly> assemblies)
    {
        var projects = matches.Select(t => assemblies.First(a => a.Types.Contains(t)).Name).ToArray();
        var names = projects.Distinct(StringComparer.Ordinal).Count() == projects.Length ? projects : matches.Select(t => t.FullName!).ToArray();
        return string.Join(", ", names[..^1]) + " and " + names[^1];
    }
}
