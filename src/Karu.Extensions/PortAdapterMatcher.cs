using System.Reflection;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using Karu.Metamodel.Infra;

namespace Karu.Extensions;

/// <summary>What is wrong between a port binding and the adapter classes. Missing, Ambiguous, NotCreatable and the three
/// shape kinds and MissingSetting are KARU931; the operation kinds are KARU932.</summary>
public enum PortProblemKind
{
    Missing,
    Ambiguous,
    Abstract,
    NotPublic,
    NoParameterlessConstructor,
    NotCreatable,
    MissingSetting,
    MissingOperation,
    DuplicateOperation,
    WrongSignature,
    InputMismatch,
    OutputMismatch,
}

/// <summary>One binding that cannot be bound, neutral of diagnostic codes and YAML positions. <see cref="Message"/> is the
/// pinned text of design D4. <see cref="Location"/> is the adapter class source (PDB) for the operation kinds, null for the
/// others.</summary>
public sealed record PortProblem(string Port, string Adapter, PortProblemKind Kind, string Message, SourceLocation? Location = null)
{
    /// <summary>KARU932 problems sit at the class source; every other kind at the binding in infra/connectors.yaml.</summary>
    public bool IsOperationProblem => Kind is PortProblemKind.MissingOperation or PortProblemKind.DuplicateOperation
        or PortProblemKind.WrongSignature or PortProblemKind.InputMismatch or PortProblemKind.OutputMismatch;
}

/// <summary>The outcome of binding: every problem in binding order, and the adapters by qualified port name (only ports
/// without a problem; ports bound to the same class share its one instance).</summary>
public sealed record PortMatchResult(IReadOnlyList<PortProblem> Problems, IReadOnlyDictionary<string, BoundAdapter> Bound);

/// <summary>
/// Binds the ports of <c>infra/connectors.yaml</c> to classes of the extension assemblies (add-connector-ports design D7).
/// Candidates are classes deriving from <see cref="PortAdapter"/>, found by simple name (as <see cref="ChannelMatcher"/>):
/// exactly one must exist, be public and non-abstract with a public parameterless constructor that does not throw, and
/// every setting it declares with <see cref="PortSettingAttribute"/> must be in the binding. Then each operation of the
/// declared port needs one public method <c>Task&lt;TOut&gt; Name(TIn input, PortCallContext context)</c> whose TIn
/// properties are the input fields and whose TOut has a property for every output field, by the CLR type table of design
/// D4 (nullable forms allowed). Bindings of undeclared ports are skipped (KARU708 reports them).
/// </summary>
public static class PortAdapterMatcher
{
    /// <param name="requireAll">True: an adapter no class names is a problem. False (a project is not built or loadable and
    /// may hold it): such adapters are left unbound without a problem.</param>
    public static PortMatchResult Match(AppModel model, ConnectorBindingDef binding, IReadOnlyList<ExtensionAssembly> assemblies, bool requireAll = true)
        => Match(model, binding, assemblies, requireAll, null);

    /// <summary>Reports each new instance before binding checks, once even when several ports share its class.</summary>
    public static PortMatchResult Match(AppModel model, ConnectorBindingDef binding, IReadOnlyList<ExtensionAssembly> assemblies, bool requireAll, Action<object>? onCreated, Func<Exception, string>? describeException = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(assemblies);
        var problems = new List<PortProblem>();
        var bound = new Dictionary<string, BoundAdapter>(StringComparer.Ordinal);
        if (binding.Bindings.Count == 0) return new PortMatchResult(problems, bound);

        var byName = assemblies.SelectMany(a => a.Types)
            .Where(t => t.IsClass && !t.ContainsGenericParameters && typeof(PortAdapter).IsAssignableFrom(t))
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToLookup(t => t.Name, StringComparer.Ordinal);
        var candidates = byName.Select(g => g.Key).ToArray();
        var instances = new Dictionary<Type, PortAdapter>();
        var locators = new Dictionary<ExtensionAssembly, SourceLocator>();
        try
        {
            foreach (var b in binding.Bindings)
            {
                if (model.FindPort(b.Port) is not { } port) continue;
                var adapter = b.Adapter;
                var before = problems.Count;
                PortProblem Problem(PortProblemKind kind, string message, SourceLocation? at = null) => new(port.QualifiedName, adapter, kind, message, at);
                var matches = byName[adapter].ToArray();

                if (matches.Length == 0)
                {
                    if (requireAll)
                        problems.Add(Problem(PortProblemKind.Missing,
                            $"No class '{adapter}' deriving from PortAdapter was found in the extension projects"
                            + (UnknownFieldException.Suggest(adapter, candidates) is { } suggestion ? $" (did you mean '{suggestion}'?)." : ".")));
                    continue;
                }
                if (matches.Length > 1)
                {
                    problems.Add(Problem(PortProblemKind.Ambiguous, $"'{adapter}' is found in {Places(matches, assemblies)}; rename one."));
                    continue;
                }
                var type = matches[0];
                var shape = $"{adapter} must be a public, non-abstract class with a public parameterless constructor.";
                if (type.IsAbstract) { problems.Add(Problem(PortProblemKind.Abstract, shape)); continue; }
                if (!type.IsVisible) { problems.Add(Problem(PortProblemKind.NotPublic, shape)); continue; }
                if (type.GetConstructor(Type.EmptyTypes) is null) { problems.Add(Problem(PortProblemKind.NoParameterlessConstructor, shape)); continue; }
                if (!instances.TryGetValue(type, out var instance))
                {
                    try { instance = (PortAdapter)Activator.CreateInstance(type)!; }
                    catch (TargetInvocationException e)
                    {
                        var cause = e.InnerException ?? e;
                        problems.Add(Problem(PortProblemKind.NotCreatable, $"{adapter} could not be created: {describeException?.Invoke(cause) ?? cause.Message}"));
                        continue;
                    }
                    instances.Add(type, instance);
                    onCreated?.Invoke(instance);
                }

                var declared = type.GetCustomAttributes<PortSettingAttribute>(inherit: true).Select(a => a.Key).Distinct(StringComparer.Ordinal).ToArray();
                foreach (var key in declared)
                    if (!b.Settings.Any(s => s.Key == key))
                        problems.Add(Problem(PortProblemKind.MissingSetting,
                            $"{adapter} needs the setting '{key}'; add it under settings of {port.QualifiedName}."));

                var assembly = assemblies.First(a => a.Types.Contains(type));
                if (!locators.TryGetValue(assembly, out var locator)) locators.Add(assembly, locator = new SourceLocator(assembly));
                var operations = new Dictionary<string, AdapterOperation>(StringComparer.Ordinal);
                var operationProblems = new List<(PortProblemKind Kind, string Message)>();
                foreach (var op in port.Operations)
                    CheckOperation(type, port.QualifiedName, op, operations, operationProblems);
                if (operationProblems.Count > 0)
                {
                    var location = locator.Locate(type);
                    foreach (var (kind, message) in operationProblems) problems.Add(Problem(kind, message, location));
                }

                if (problems.Count == before)
                    bound.Add(port.QualifiedName, new BoundAdapter(port.QualifiedName, instance, declared, operations));
            }
        }
        finally
        {
            foreach (var l in locators.Values) l.Dispose();
        }
        return new PortMatchResult(problems, bound);
    }

    /// <summary>Checks one adapter instance against one declared port, with the checks and texts of <see cref="Match"/>
    /// (for test helpers): every declared <see cref="PortSettingAttribute"/> key must be in <paramref name="settingKeys"/>
    /// (KARU931 text) and every operation of the port needs a matching method (KARU932 texts, no source location).
    /// Returns the bound adapter when there is no problem, otherwise null.</summary>
    public static BoundAdapter? Check(PortDef port, PortAdapter adapter, IEnumerable<string> settingKeys, out IReadOnlyList<PortProblem> problems)
    {
        ArgumentNullException.ThrowIfNull(port);
        ArgumentNullException.ThrowIfNull(adapter);
        ArgumentNullException.ThrowIfNull(settingKeys);
        var type = adapter.GetType();
        var list = new List<PortProblem>();
        problems = list;
        var given = settingKeys.ToHashSet(StringComparer.Ordinal);
        var declared = type.GetCustomAttributes<PortSettingAttribute>(inherit: true).Select(a => a.Key).Distinct(StringComparer.Ordinal).ToArray();
        foreach (var key in declared)
            if (!given.Contains(key))
                list.Add(new PortProblem(port.QualifiedName, type.Name, PortProblemKind.MissingSetting,
                    $"{type.Name} needs the setting '{key}'; add it under settings of {port.QualifiedName}."));
        var operations = new Dictionary<string, AdapterOperation>(StringComparer.Ordinal);
        var operationProblems = new List<(PortProblemKind Kind, string Message)>();
        foreach (var op in port.Operations)
            CheckOperation(type, port.QualifiedName, op, operations, operationProblems);
        foreach (var (kind, message) in operationProblems)
            list.Add(new PortProblem(port.QualifiedName, type.Name, kind, message));
        return list.Count == 0 ? new BoundAdapter(port.QualifiedName, adapter, declared, operations) : null;
    }

    static void CheckOperation(Type type, string port, PortOperationDef op, Dictionary<string, AdapterOperation> operations, List<(PortProblemKind, string)> problems)
    {
        var adapter = type.Name;
        var methods = type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(m => m.Name == op.Name && m.DeclaringType != typeof(object)).ToArray();
        if (methods.Length == 0)
        {
            problems.Add((PortProblemKind.MissingOperation,
                $"{adapter} has no method for operation '{op.Name}' of {port}; add public Task<TOut> {op.Name}(TIn input, PortCallContext context)."));
            return;
        }
        if (methods.Length > 1)
        {
            problems.Add((PortProblemKind.DuplicateOperation, $"{adapter} has {methods.Length} methods named '{op.Name}'; keep one."));
            return;
        }
        var method = methods[0];
        var parameters = method.GetParameters();
        var returns = method.ReturnType;
        if (parameters.Length != 2 || parameters[1].ParameterType != typeof(PortCallContext) || !IsModelType(parameters[0].ParameterType)
            || !returns.IsGenericType || returns.GetGenericTypeDefinition() != typeof(Task<>) || !IsModelType(returns.GetGenericArguments()[0]))
        {
            problems.Add((PortProblemKind.WrongSignature, $"{adapter}.{op.Name} must take (TIn input, PortCallContext context) and return Task<TOut>."));
            return;
        }
        Type input = parameters[0].ParameterType, output = returns.GetGenericArguments()[0];
        var before = problems.Count;
        var prefix = $"{adapter}.{op.Name}";

        foreach (var field in op.Input)
            CheckField(prefix, "input", field, input, PortProblemKind.InputMismatch, problems);
        var inputNames = op.Input.Select(f => Pascal(f.Name)).ToHashSet(StringComparer.Ordinal);
        foreach (var p in Properties(input).Where(p => !inputNames.Contains(p.Name)))
            problems.Add((PortProblemKind.InputMismatch,
                $"{prefix}: {input.Name}.{p.Name} is not an input field; "
                + (op.Input.Count == 0 ? "this operation has no input fields." : $"the input fields are {string.Join(", ", op.Input.Select(f => f.Name))}.")));
        foreach (var field in op.Output)
            CheckField(prefix, "output", field, output, PortProblemKind.OutputMismatch, problems);
        // The gateway refuses an unknown output property on every call (design D8 step 4), so refuse it at load.
        var outputNames = op.Output.Select(f => Pascal(f.Name)).ToHashSet(StringComparer.Ordinal);
        foreach (var p in Properties(output).Where(p => !outputNames.Contains(p.Name)))
            problems.Add((PortProblemKind.OutputMismatch,
                $"{prefix}: {output.Name}.{p.Name} is not an output field; "
                + (op.Output.Count == 0 ? "this operation has no output fields." : $"the output fields are {string.Join(", ", op.Output.Select(f => f.Name))}.")));

        if (problems.Count == before) operations.Add(op.Name, new AdapterOperation(method, input, output));
    }

    static void CheckField(string prefix, string side, PortFieldDef field, Type holder, PortProblemKind kind, List<(PortProblemKind, string)> problems)
    {
        var name = Pascal(field.Name);
        var property = Properties(holder).FirstOrDefault(p => p.Name == name);
        if (property is null)
        {
            problems.Add((kind, $"{prefix}: {side} field '{field.Name}' has no property {name} in {holder.Name}."));
            return;
        }
        var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        if (field.Type == FieldType.Value)
        {
            if (!IsModelType(type))
            {
                problems.Add((kind, $"{prefix}: {side} field '{field.Name}' is the value object {field.ValueObject}, but {holder.Name}.{name} is {type.Name}."));
                return;
            }
            foreach (var part in field.Parts)
            {
                var partName = Pascal(part.Name);
                var partProperty = Properties(type).FirstOrDefault(p => p.Name == partName);
                if (partProperty is null)
                {
                    problems.Add((kind, $"{prefix}: field '{field.Name}' is the value object {field.ValueObject}, but {type.Name} has no property {partName}."));
                    continue;
                }
                var partType = Nullable.GetUnderlyingType(partProperty.PropertyType) ?? partProperty.PropertyType;
                if (Clr(part.Type) is { } expected && partType != expected)
                    problems.Add((kind, $"{prefix}: field '{field.Name}' is the value object {field.ValueObject}, but {type.Name}.{partName} is {partType.Name}, not {expected.Name}."));
            }
            // An extra property would be an unknown part of the value on the way back (design D8 step 4).
            var partNames = field.Parts.Select(p => Pascal(p.Name)).ToHashSet(StringComparer.Ordinal);
            foreach (var extra in Properties(type).Where(p => !partNames.Contains(p.Name)))
                problems.Add((kind, $"{prefix}: field '{field.Name}' is the value object {field.ValueObject}, but {type.Name}.{extra.Name} is not one of its parts; the parts are {string.Join(", ", field.Parts.Select(p => p.Name))}."));
            return;
        }
        var wanted = Clr(field.Type)!;
        if (type != wanted)
            problems.Add((kind, $"{prefix}: {side} field '{field.Name}' is {field.Type.ToString().ToLowerInvariant()}, but {holder.Name}.{name} is {type.Name}."));
    }

    /// <summary>The CLR type of a scalar field (design D4); null for a type a port never has (an enum part is not checked).</summary>
    static Type? Clr(FieldType type) => type switch
    {
        FieldType.String => typeof(string),
        FieldType.Int => typeof(int),
        FieldType.Decimal => typeof(decimal),
        FieldType.Bool => typeof(bool),
        FieldType.Date => typeof(DateOnly),
        FieldType.DateTime => typeof(DateTime),
        _ => null,
    };

    /// <summary>TIn, TOut and value object types are classes or records, not strings or arrays.</summary>
    static bool IsModelType(Type t) => t.IsClass && t != typeof(string) && !t.IsArray && !t.IsAbstract;

    static IEnumerable<PropertyInfo> Properties(Type t) =>
        t.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.GetIndexParameters().Length == 0 && p.GetMethod is { IsPublic: true } && p.Name != "EqualityContract");

    static string Pascal(string name) => name.Length == 0 ? name : char.ToUpperInvariant(name[0]) + name[1..];

    static string Places(Type[] matches, IReadOnlyList<ExtensionAssembly> assemblies)
    {
        var projects = matches.Select(t => assemblies.First(a => a.Types.Contains(t)).Name).ToArray();
        var names = projects.Distinct(StringComparer.Ordinal).Count() == projects.Length ? projects : matches.Select(t => t.FullName!).ToArray();
        return string.Join(", ", names[..^1]) + " and " + names[^1];
    }
}
