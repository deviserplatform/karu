namespace Karu.Metamodel;

/// <summary>What a contract is: a calculation returns a value, a rule checks a record.</summary>
public enum ContractKind { Calculation, Rule }

/// <summary>A contract of a feature: a calculation or rule that a C# extension implements (design D3).</summary>
public sealed record ContractDef
{
    /// <param name="name">Contract name, e.g. IsPremium.</param>
    /// <param name="feature">Folder name of the declaring feature, e.g. catalogue.</param>
    /// <param name="input">Qualified name of the input entity, e.g. Catalogue.Product.</param>
    /// <param name="output">The calculation's value type (string, int, decimal, bool, date or datetime); null for a rule.</param>
    /// <param name="reads">Qualified names of the entities the implementation depends on, in declaration order
    /// (a declaration only); empty when absent.</param>
    public ContractDef(string name, string feature, ContractKind kind, string input, FieldType? output, IReadOnlyList<string> reads)
    {
        if (!input.Contains('.')) throw new ArgumentException($"Contract {name}: the input must be qualified, e.g. Catalogue.Product", nameof(input));
        if (reads.Any(r => !r.Contains('.')))
            throw new ArgumentException($"Contract {name}: reads must be qualified entity names, e.g. Catalogue.Product", nameof(reads));
        if (kind == ContractKind.Calculation && output == null)
            throw new ArgumentException($"Contract {name} is a calculation and needs an output", nameof(output));
        if (kind == ContractKind.Rule && output != null)
            throw new ArgumentException($"Contract {name} is a rule; a rule has no output", nameof(output));
        if (output is FieldType.Id or FieldType.Ref or FieldType.Enum)
            throw new ArgumentException($"Contract {name}: a calculation's output is string, int, decimal, bool, date or datetime, not {output}", nameof(output));
        Name = name;
        Feature = feature;
        Kind = kind;
        Input = input;
        Output = output;
        Reads = reads.ToArray();
    }

    public string Name { get; }
    /// <summary>Folder name of the declaring feature, e.g. catalogue.</summary>
    public string Feature { get; }
    public ContractKind Kind { get; }
    /// <summary>Qualified name of the input entity, e.g. Catalogue.Product.</summary>
    public string Input { get; }
    /// <summary>The value type of a calculation; null for a rule.</summary>
    public FieldType? Output { get; }
    /// <summary>Qualified names of the entities named in <c>reads</c>, in declaration order.</summary>
    public IReadOnlyList<string> Reads { get; }

    /// <summary>e.g. Catalogue.IsPremium.</summary>
    public string QualifiedName => $"{Naming.PascalCase(Feature)}.{Name}";
}
