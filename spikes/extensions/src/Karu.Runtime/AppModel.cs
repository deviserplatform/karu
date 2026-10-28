using Karu.Model.Yaml;
using Karu.Sdk;

namespace Karu.Runtime;

public sealed record ContractSpec(string Name, ExtensionKind Kind, string Input, string? Output)
{
    /// <summary>CLR type a calculation must return for this contract's YAML output type.</summary>
    public Type? OutputClrType => Output is null ? null : FieldSchema.ClrTypeFor(Output);
}

/// <summary>The slice of the application model this spike needs: entities and contracts.</summary>
public sealed class AppModel
{
    public required IReadOnlyDictionary<string, EntitySchema> Entities { get; init; }
    public required IReadOnlyDictionary<string, ContractSpec> Contracts { get; init; }

    public EntitySchema Entity(string name) =>
        Entities.TryGetValue(name, out var e) ? e : throw new KeyNotFoundException($"Unknown entity '{name}'.");

    public static AppModel LoadDirectory(string root)
    {
        var features = Directory.EnumerateFiles(root, "*.app.yaml", SearchOption.AllDirectories)
            .Select(p => ModelYaml.Parse(p, File.ReadAllText(p))).ToList();
        return From(features);
    }

    public static AppModel From(IEnumerable<YamlFeature> features)
    {
        var entities = new Dictionary<string, EntitySchema>(StringComparer.Ordinal);
        var contracts = new Dictionary<string, ContractSpec>(StringComparer.Ordinal);
        foreach (var f in features)
        {
            foreach (var e in f.Entities)
                entities.Add(e.Name, new EntitySchema(
                    e.Name,
                    e.Fields.Select(x => new FieldSchema(x.Name, x.Type, x.Required, x.Values, x.Ref)),
                    e.Children.ToDictionary(c => c.Key, c => c.Value)));
            foreach (var c in f.Contracts)
                contracts.Add(c.Name, new ContractSpec(c.Name, c.Kind switch
                {
                    "calculation" => ExtensionKind.Calculation,
                    "rule" => ExtensionKind.Rule,
                    _ => throw new InvalidDataException($"Contract {c.Name}: unknown kind '{c.Kind}'"),
                }, c.Input, c.Output));
        }
        return new AppModel { Entities = entities, Contracts = contracts };
    }
}
