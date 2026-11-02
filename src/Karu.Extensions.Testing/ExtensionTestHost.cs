using System.Reflection;
using Karu.Extensions.Sdk;
using Karu.Metamodel;
using ContractKind = Karu.Extensions.Sdk.ContractKind;
using Karu.Model;
using Karu.Model.Diagnostics;
using Karu.Model.Extensions;

namespace Karu.Extensions.Testing;

/// <summary>
/// Loads a model folder and one extension assembly for unit tests (design D13):
/// <code>
/// var host = ExtensionTestHost.Load("&lt;model folder&gt;", typeof(IsPremium).Assembly);
/// var product = host.Record("Catalogue.Product", new() { ["price"] = 1500m, ["warrantyMonths"] = 6 });
/// bool premium = host.Calculate&lt;bool&gt;("Catalogue.IsPremium", product);
/// RuleOutcome outcome = host.Check("Catalogue.PremiumNeedsWarranty", product);
/// </code>
/// Calls go through <see cref="InProcessInvoker"/> and the JSON wire format, as at runtime.
/// </summary>
public sealed class ExtensionTestHost
{
    readonly AppModel _model;
    readonly InProcessInvoker _invoker;
    readonly Dictionary<string, ContractSchema> _bound;
    readonly string _assembly;

    ExtensionTestHost(AppModel model, string root, string assembly, IReadOnlyList<BoundContract> bound)
    {
        _model = model;
        ModelRoot = root;
        _assembly = assembly;
        _invoker = new InProcessInvoker(bound);
        _bound = bound.ToDictionary(b => b.Schema.QualifiedName, b => b.Schema, StringComparer.Ordinal);
    }

    /// <summary>The absolute model folder.</summary>
    public string ModelRoot { get; }

    /// <summary>The application model built from the folder.</summary>
    public AppModel Model => _model;

    /// <summary>
    /// Builds the metamodel of <paramref name="modelFolder"/> and matches the classes of <paramref name="assembly"/>
    /// (already loaded in the test's context; no load context is used) against its contracts. Contracts the assembly
    /// does not implement are fine. Model errors, and every other mismatch, throw <see cref="ExtensionTestException"/>
    /// with the diagnostics as <c>karu validate</c> prints them.
    /// </summary>
    public static ExtensionTestHost Load(string modelFolder, Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(modelFolder);
        ArgumentNullException.ThrowIfNull(assembly);
        var loaded = ModelLoader.Load(modelFolder);
        var build = MetamodelBuilder.Build(loaded);
        if (build.Model is not { } model)
        {
            var errors = ExtensionLoader.Sort(build.Diagnostics);
            throw new ExtensionTestException(Lines($"The model at {loaded.Root} has errors:", errors), errors);
        }

        var match = ContractMatcher.Match(model, [ExtensionAssembly.FromLoaded(assembly)], requireAll: false);
        if (match.Problems.Count > 0)
        {
            var problems = ExtensionLoader.Sort(match.Problems.Select(p => ExtensionLoader.Diagnose(p, loaded)).ToList());
            throw new ExtensionTestException(
                Lines($"Assembly {assembly.GetName().Name} does not match the model at {loaded.Root}:", problems), problems);
        }
        return new ExtensionTestHost(model, loaded.Root, assembly.GetName().Name!, match.Bound);
    }

    /// <summary>Builds a record of <paramref name="entity"/> (qualified, e.g. <c>Catalogue.Product</c>) with
    /// <see cref="EntityRecord.Create"/>: unset fields are null, an unknown field throws the SDK's
    /// <see cref="UnknownFieldException"/> (did-you-mean), a value of the wrong type its <see cref="FieldTypeException"/>.
    /// Computed fields may be set (rules see them); calculations reject them, as at runtime. An unknown entity throws
    /// <see cref="ExtensionTestException"/>.</summary>
    public EntityRecord Record(string entity, Dictionary<string, object?> values)
    {
        ArgumentNullException.ThrowIfNull(entity);
        ArgumentNullException.ThrowIfNull(values);
        var def = _model.FindEntity(entity) ?? throw new ExtensionTestException(
            $"The model has no entity '{entity}'.{Hint(entity, _model.Entities.Select(e => e.QualifiedName))}");
        return EntityRecord.Create(SchemaMap.Entity(def), values);
    }

    /// <summary>Runs calculation <paramref name="contract"/> on <paramref name="record"/> and reads its value as
    /// <typeparamref name="T"/> (the contract output's CLR type, or its nullable form). A failure, a computed value in the
    /// input, or a wrong <typeparamref name="T"/> throws <see cref="ExtensionTestException"/>.</summary>
    public T Calculate<T>(string contract, EntityRecord record)
    {
        var schema = Contract(contract, record, ContractKind.Calculation);
        var result = Invoke(contract, record);
        var output = schema.Output!.Value;
        var clr = WireFormat.ClrType(output);
        var requested = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
        if (requested != clr && typeof(T) != typeof(object))
            throw new ExtensionTestException(
                $"Contract '{contract}' returns {WireFormat.TypeName(output)}; calculate it as {clr.Name}, not as {typeof(T).Name}.");
        var value = WireFormat.Read(output, result.Value!.Value);
        if (value is null)
        {
            if (typeof(T).IsValueType && Nullable.GetUnderlyingType(typeof(T)) is null)
                throw new ExtensionTestException($"Contract '{contract}' returned null; calculate it as {clr.Name}? instead.");
            return default!;
        }
        return (T)value;
    }

    /// <summary>Runs rule <paramref name="contract"/> on <paramref name="record"/>. A failure throws
    /// <see cref="ExtensionTestException"/> with the failure text.</summary>
    public RuleOutcome Check(string contract, EntityRecord record)
    {
        Contract(contract, record, ContractKind.Rule);
        var result = Invoke(contract, record);
        return new RuleOutcome(result.Valid!.Value, result.Errors);
    }

    InvocationResult Invoke(string contract, EntityRecord record)
    {
        // The result goes through its JSON text too, so both directions of the wire format are exercised.
        var result = InvocationResult.FromJson(_invoker.InvokeAsync(contract, record.ToJson()).GetAwaiter().GetResult().ToJson());
        if (result.Failure is { } failure) throw new ExtensionTestException(failure);
        return result;
    }

    ContractSchema Contract(string contract, EntityRecord record, ContractKind kind)
    {
        ArgumentNullException.ThrowIfNull(contract);
        ArgumentNullException.ThrowIfNull(record);
        var def = _model.FindContract(contract) ?? throw new ExtensionTestException(
            $"The model declares no contract '{contract}'.{Hint(contract, _model.Contracts.Select(c => c.QualifiedName))}");
        if (!_bound.TryGetValue(def.QualifiedName, out var schema))
            throw new ExtensionTestException($"Contract '{contract}' is not implemented in {_assembly}.");
        if (schema.Kind != kind)
            throw new ExtensionTestException(kind == ContractKind.Calculation
                ? $"Contract '{contract}' is a rule; use Check, not Calculate."
                : $"Contract '{contract}' is a calculation; use Calculate, not Check.");
        if (record.Entity != schema.Input.QualifiedName)
            throw new ExtensionTestException(
                $"Contract '{contract}' takes a {schema.Input.QualifiedName} record, not a {record.Entity} record.");
        return schema;
    }

    static string Hint(string name, IEnumerable<string> known) =>
        UnknownFieldException.Suggest(name, known) is { } s ? $" Did you mean '{s}'?" : "";

    static string Lines(string header, IEnumerable<Diagnostic> diagnostics) =>
        string.Join(Environment.NewLine, diagnostics.Select(d => "  " + d).Prepend(header));
}
