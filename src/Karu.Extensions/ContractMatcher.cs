using System.Reflection;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using MetaKind = Karu.Metamodel.ContractKind;

namespace Karu.Extensions;

/// <summary>The outcome of matching: every problem, in assembly order then class name order (NotImplemented last, in
/// model order), and the contracts bound to their implementation instance (one instance per class).</summary>
public sealed record MatchResult(IReadOnlyList<MatchProblem> Problems, IReadOnlyList<BoundContract> Bound);

/// <summary>
/// Matches extension classes to the model's contracts (design D6, step 4; add-handlers-and-events design D6). A
/// candidate is every public or non-public, non-abstract, non-generic class that implements <see cref="ICalculation"/>,
/// <see cref="IRule"/>, <see cref="ICommandHandler"/>, <see cref="IEventSubscriber"/>, <see cref="IApproverResolver"/> or <see cref="IRowFilter"/>; abstract classes are skipped
/// silently. The class's kind comes from the interface it implements (the first of that order). Per class, the first failing check is reported: [KaruContract] attribute, public, public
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
        => Match(model, assemblies, requireAll, null);

    /// <summary>Reports every constructed instance to its lifetime owner, including instances rejected by later checks.</summary>
    public static MatchResult Match(AppModel model, IReadOnlyList<ExtensionAssembly> assemblies, bool requireAll, Action<object>? onCreated, Func<Exception, string>? describeException = null)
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

                var fits = contract.Kind switch
                {
                    MetaKind.Calculation => typeof(ICalculation).IsAssignableFrom(type),
                    MetaKind.Rule => typeof(IRule).IsAssignableFrom(type),
                    MetaKind.CommandHandler => typeof(ICommandHandler).IsAssignableFrom(type),
                    MetaKind.EventHandler => typeof(IEventSubscriber).IsAssignableFrom(type),
                    MetaKind.ApproverResolver => typeof(IApproverResolver).IsAssignableFrom(type),
                    MetaKind.RowFilter => typeof(IRowFilter).IsAssignableFrom(type),
                    _ => throw new ArgumentOutOfRangeException(nameof(model), contract.Kind, null),
                };
                if (!fits)
                {
                    problems.Add(Problem(MatchProblemKind.WrongKind) with
                    {
                        Expected = KindName(contract.Kind),
                        Actual = KindName(ClassKind(type)),
                    });
                    continue;
                }

                if (contract.Kind == MetaKind.CommandHandler && OverridesNeitherHandle(type))
                {
                    problems.Add(Problem(MatchProblemKind.NeitherHandle));
                    continue;
                }

                object instance;
                try { instance = Activator.CreateInstance(type)!; }
                catch (TargetInvocationException e)
                {
                    var cause = e.InnerException ?? e;
                    problems.Add(Problem(MatchProblemKind.NotCreatable) with { Actual = describeException?.Invoke(cause) ?? cause.Message });
                    continue;
                }

                onCreated?.Invoke(instance);
                switch (contract.Kind)
                {
                    case MetaKind.Calculation:
                        var output = OutputType(type, (ICalculation)instance);
                        var expected = contract.Output!.Value;
                        if (OutputKind(output) != expected)
                        {
                            problems.Add(Problem(MatchProblemKind.WrongOutput) with { Expected = TypeName(expected), Actual = TypeName(output) });
                            continue;
                        }
                        break;
                    case MetaKind.Rule:
                    case MetaKind.CommandHandler:
                    case MetaKind.EventHandler:
                    case MetaKind.ApproverResolver:
                    case MetaKind.RowFilter:
                        break; // no output to check
                    default:
                        throw new ArgumentOutOfRangeException(nameof(model), contract.Kind, null);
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

    /// <summary>A <see cref="CommandHandler"/> whose two <c>Handle</c> methods are both the base class's: the default of the
    /// two-argument form throws, so the class would fail on every run.</summary>
    static bool OverridesNeitherHandle(Type type)
    {
        if (!typeof(CommandHandler).IsAssignableFrom(type)) return false;
        var plain = type.GetMethod("Handle", [typeof(EntityRecord), typeof(EntityRecord)]);
        var withContext = type.GetMethod("Handle", [typeof(EntityRecord), typeof(EntityRecord), typeof(HandlerContext)]);
        return plain?.DeclaringType == typeof(CommandHandler) && withContext?.DeclaringType == typeof(CommandHandler);
    }

    static bool IsCandidate(Type t) =>
        t.IsClass && !t.IsAbstract && !t.ContainsGenericParameters && ClassKindOrNull(t) is not null;

    /// <summary>The kind a class implements, by interface: <see cref="ICalculation"/>, <see cref="IRule"/>,
    /// <see cref="ICommandHandler"/>, <see cref="IEventSubscriber"/>, <see cref="IApproverResolver"/>, <see cref="IRowFilter"/> (the first of that order); null for none.</summary>
    static MetaKind? ClassKindOrNull(Type t) =>
        typeof(ICalculation).IsAssignableFrom(t) ? MetaKind.Calculation
        : typeof(IRule).IsAssignableFrom(t) ? MetaKind.Rule
        : typeof(ICommandHandler).IsAssignableFrom(t) ? MetaKind.CommandHandler
        : typeof(IEventSubscriber).IsAssignableFrom(t) ? MetaKind.EventHandler
        : typeof(IApproverResolver).IsAssignableFrom(t) ? MetaKind.ApproverResolver
        : typeof(IRowFilter).IsAssignableFrom(t) ? MetaKind.RowFilter
        : null;

    static MetaKind ClassKind(Type t) =>
        ClassKindOrNull(t) ?? throw new ArgumentException($"{t.FullName} implements no contract interface.", nameof(t));

    /// <summary>Calculation, Rule, CommandHandler, EventSubscriber, ApproverResolver or RowFilter for classes deriving from the base classes, else the
    /// interface name of the class's kind.</summary>
    static string BaseName(Type type)
    {
        for (var b = type.BaseType; b is not null; b = b.BaseType)
        {
            if (b.IsGenericType && b.GetGenericTypeDefinition() == typeof(Calculation<>)) return "Calculation";
            if (b == typeof(Rule)) return nameof(Rule);
            if (b == typeof(CommandHandler)) return nameof(CommandHandler);
            if (b == typeof(EventSubscriber)) return nameof(EventSubscriber);
            if (b == typeof(ApproverResolver)) return nameof(ApproverResolver);
            if (b == typeof(RowFilter)) return nameof(RowFilter);
        }
        return ClassKind(type) switch
        {
            MetaKind.Calculation => nameof(ICalculation),
            MetaKind.Rule => nameof(IRule),
            MetaKind.CommandHandler => nameof(ICommandHandler),
            MetaKind.EventHandler => nameof(IEventSubscriber),
            MetaKind.ApproverResolver => nameof(IApproverResolver),
            MetaKind.RowFilter => nameof(IRowFilter),
            var other => throw new ArgumentOutOfRangeException(nameof(type), other, null),
        };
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

    static string KindName(MetaKind kind) => kind switch
    {
        MetaKind.Calculation => "calculation",
        MetaKind.Rule => "rule",
        MetaKind.CommandHandler => "command handler",
        MetaKind.EventHandler => "event handler",
        MetaKind.ApproverResolver => "approverResolver",
        MetaKind.RowFilter => "rowFilter",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };
}
