using System.Reflection;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using MetaKind = Karu.Metamodel.ContractKind;

namespace Karu.Extensions;

/// <summary>The outcome of matching: every problem, in assembly order then class name order (NotImplemented last, in
/// model order), and the contracts bound to their implementation instance (one instance per class).</summary>
public sealed record MatchResult(IReadOnlyList<MatchProblem> Problems, IReadOnlyList<BoundContract> Bound);

/// <summary>
/// Matches extension classes to the model's contracts (design D6, step 4). A candidate is every public or non-public,
/// non-abstract, non-generic class that implements <see cref="ICalculation"/> or <see cref="IRule"/>; abstract classes
/// are skipped silently. Per class, the first failing check is reported: [KaruContract] attribute, public, public
/// parameterless constructor (KARU920); the contract is declared (KARU916); not implemented before (KARU919); kind
/// (KARU917); output (KARU918). The first usable class naming a contract implements it, even when its kind or output
/// is wrong. An unusable class (KARU920) that names a declared contract implements nothing, but the contract gets no
/// KARU915 on top.
/// </summary>
public static class ContractMatcher
{
    /// <param name="assemblies">The extension assemblies in load order (project folder order).</param>
    /// <param name="requireAll">True (validate, runtime): a declared contract that no class names is NotImplemented.
    /// False (test helpers on one assembly): contracts the assemblies do not implement are fine.</param>
    public static MatchResult Match(AppModel model, IReadOnlyList<ExtensionAssembly> assemblies, bool requireAll = true)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(assemblies);
        var problems = new List<MatchProblem>();
        var bound = new List<BoundContract>();
        var claimed = new Dictionary<string, (Type Type, SourceLocation Location)>(StringComparer.Ordinal);
        var named = new HashSet<string>(StringComparer.Ordinal); // every declared contract some class names
        var declared = model.Contracts.Select(c => c.QualifiedName).ToArray();

        foreach (var assembly in assemblies)
        {
            using var locator = new SourceLocator(assembly);
            foreach (var type in assembly.Types.Where(IsCandidate).OrderBy(t => t.FullName, StringComparer.Ordinal))
            {
                var location = locator.Locate(type);
                var attribute = type.GetCustomAttribute<KaruContractAttribute>(inherit: true);
                MatchProblem Problem(MatchProblemKind kind) => new(kind, attribute?.QualifiedName, type, location);

                if (attribute is null)
                {
                    problems.Add(Problem(MatchProblemKind.NoAttribute) with { Actual = BaseName(type) });
                    continue;
                }
                var name = attribute.QualifiedName;
                var contract = model.FindContract(name);
                var unusable = !type.IsVisible ? MatchProblemKind.NotPublic
                    : type.GetConstructor(Type.EmptyTypes) is null ? MatchProblemKind.NoParameterlessConstructor
                    : (MatchProblemKind?)null;
                if (unusable is { } u)
                {
                    problems.Add(Problem(u) with { Actual = BaseName(type) });
                    if (contract is not null) named.Add(name);
                    continue;
                }
                if (contract is null)
                {
                    problems.Add(Problem(MatchProblemKind.UnknownContract) with { Suggestion = UnknownFieldException.Suggest(name, declared) });
                    continue;
                }
                if (claimed.TryGetValue(name, out var first))
                {
                    problems.Add(Problem(MatchProblemKind.Duplicate) with { First = first.Type, FirstLocation = first.Location });
                    continue;
                }
                claimed.Add(name, (type, location));
                named.Add(name);

                var isCalculation = typeof(ICalculation).IsAssignableFrom(type);
                var isRule = typeof(IRule).IsAssignableFrom(type);
                var fits = contract.Kind == MetaKind.Calculation ? isCalculation : isRule;
                if (!fits)
                {
                    problems.Add(Problem(MatchProblemKind.WrongKind) with
                    {
                        Expected = KindName(contract.Kind),
                        Actual = KindName(isCalculation ? MetaKind.Calculation : MetaKind.Rule),
                    });
                    continue;
                }

                object instance;
                try { instance = Activator.CreateInstance(type)!; }
                catch (TargetInvocationException e)
                {
                    problems.Add(Problem(MatchProblemKind.NotCreatable) with { Actual = (e.InnerException ?? e).Message });
                    continue;
                }

                if (contract.Kind == MetaKind.Calculation)
                {
                    var output = OutputType(type, (ICalculation)instance);
                    var expected = contract.Output!.Value;
                    if (OutputKind(output) != expected)
                    {
                        problems.Add(Problem(MatchProblemKind.WrongOutput) with { Expected = TypeName(expected), Actual = TypeName(output) });
                        continue;
                    }
                }
                bound.Add(new BoundContract(SchemaMap.Contract(contract, model), instance));
            }
        }

        if (requireAll)
        {
            var projects = assemblies.Select(a => a.Name).ToArray();
            foreach (var contract in model.Contracts)
                if (!named.Contains(contract.QualifiedName))
                    problems.Add(new MatchProblem(MatchProblemKind.NotImplemented, contract.QualifiedName, null, null)
                    {
                        Expected = KindName(contract.Kind),
                        Projects = projects,
                    });
        }
        return new MatchResult(problems, bound);
    }

    static bool IsCandidate(Type t) =>
        t.IsClass && !t.IsAbstract && !t.ContainsGenericParameters &&
        (typeof(ICalculation).IsAssignableFrom(t) || typeof(IRule).IsAssignableFrom(t));

    /// <summary>Calculation or Rule for classes deriving from the base classes, else the interface name.</summary>
    static string BaseName(Type type)
    {
        for (var b = type.BaseType; b is not null; b = b.BaseType)
        {
            if (b.IsGenericType && b.GetGenericTypeDefinition() == typeof(Calculation<>)) return "Calculation";
            if (b == typeof(Rule)) return "Rule";
        }
        return typeof(ICalculation).IsAssignableFrom(type) ? nameof(ICalculation) : nameof(IRule);
    }

    /// <summary><c>TOut</c> of <see cref="Calculation{TOut}"/>, else the instance's <see cref="ICalculation.OutputType"/>;
    /// nullable unwrapped.</summary>
    static Type OutputType(Type type, ICalculation instance)
    {
        Type? output = null;
        for (var b = type.BaseType; b is not null && output is null; b = b.BaseType)
            if (b.IsGenericType && b.GetGenericTypeDefinition() == typeof(Calculation<>))
                output = b.GetGenericArguments()[0];
        output ??= instance.OutputType;
        return Nullable.GetUnderlyingType(output) ?? output;
    }

    /// <summary>string → String, int → Int, decimal → Decimal, bool → Bool, DateOnly → Date, DateTime → DateTime;
    /// null for any other type.</summary>
    public static FieldType? OutputKind(Type clrType)
    {
        var t = Nullable.GetUnderlyingType(clrType) ?? clrType;
        return t == typeof(string) ? FieldType.String
            : t == typeof(int) ? FieldType.Int
            : t == typeof(decimal) ? FieldType.Decimal
            : t == typeof(bool) ? FieldType.Bool
            : t == typeof(DateOnly) ? FieldType.Date
            : t == typeof(DateTime) ? FieldType.DateTime
            : null;
    }

    static string TypeName(FieldType type) => type.ToString().ToLowerInvariant();

    static string TypeName(Type clrType) => OutputKind(clrType) is { } kind ? TypeName(kind) : clrType.Name;

    static string KindName(MetaKind kind) => kind == MetaKind.Calculation ? "calculation" : "rule";
}
