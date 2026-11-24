namespace Karu.Metamodel;

/// <summary>What a contract is: a calculation returns a value, a rule checks a record, a command handler changes the
/// record its command saves, an event handler reacts to an event, and a row filter narrows which records of an entity a
/// caller sees.</summary>
public enum ContractKind { Calculation, Rule, CommandHandler, EventHandler, ApproverResolver, RowFilter }

/// <summary>A contract of a feature: a calculation, rule, command handler or event handler that a C# extension
/// implements (add-extension-sdk design D3, add-handlers-and-events design D2).</summary>
public sealed record ContractDef
{
    /// <param name="name">Contract name, e.g. IsPremium.</param>
    /// <param name="feature">Folder name of the declaring feature, e.g. catalogue.</param>
    /// <param name="input">Qualified name of the input entity, e.g. Catalogue.Product; the empty string for an event
    /// handler, which receives its event instead. For a row filter: the filtered entity (YAML <c>entity</c>).</param>
    /// <param name="output">The calculation's value type (string, int, decimal, bool, date or datetime); null for the
    /// other kinds.</param>
    /// <param name="reads">Qualified names of the entities the implementation depends on, in declaration order
    /// (a declaration only); empty when absent.</param>
    /// <param name="event">An event handler's event, qualified (e.g. Catalogue.ProductRepriced); null for the other
    /// kinds.</param>
    /// <param name="uses">Qualified names of the ports a command handler calls (e.g. Customers.TaxRegistry), in declaration
    /// order, each once; only a command handler may have any. Null or empty when absent.</param>
    public ContractDef(string name, string feature, ContractKind kind, string input, FieldType? output, IReadOnlyList<string> reads,
        string? @event = null, IReadOnlyList<string>? uses = null, HandlerDataDef? data = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        switch (kind)
        {
            case ContractKind.Calculation:
                if (output == null) throw new ArgumentException($"Contract {name} is a calculation and needs an output", nameof(output));
                RequireInputWithoutEvent(name, "a calculation", input, @event);
                break;
            case ContractKind.Rule:
                if (output != null) throw new ArgumentException($"Contract {name} is a rule; a rule has no output", nameof(output));
                RequireInputWithoutEvent(name, "a rule", input, @event);
                break;
            case ContractKind.CommandHandler:
                if (output != null)
                    throw new ArgumentException($"Contract {name} is a command handler; a command handler has no output", nameof(output));
                RequireInputWithoutEvent(name, "a command handler", input, @event);
                break;
            case ContractKind.ApproverResolver:
                if (output != null) throw new ArgumentException($"Contract {name} is an approver resolver and has no output", nameof(output));
                RequireInputWithoutEvent(name, "an approver resolver", input, @event);
                break;
            case ContractKind.RowFilter:
                if (output != null) throw new ArgumentException($"Contract {name} is a row filter and has no output", nameof(output));
                RequireInputWithoutEvent(name, "a row filter", input, @event);
                break;
            case ContractKind.EventHandler:
                if (output != null)
                    throw new ArgumentException($"Contract {name} is an event handler; an event handler has no output", nameof(output));
                if (input.Length > 0)
                    throw new ArgumentException($"Contract {name} is an event handler, which receives its event, not a record; its input is empty", nameof(input));
                if (string.IsNullOrEmpty(@event))
                    throw new ArgumentException($"Contract {name} is an event handler and needs an event", nameof(@event));
                if (!@event.Contains('.'))
                    throw new ArgumentException($"Contract {name}: the event must be qualified, e.g. Catalogue.ProductRepriced", nameof(@event));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(kind), kind, null);
        }
        if (reads.Any(r => !r.Contains('.')))
            throw new ArgumentException($"Contract {name}: reads must be qualified entity names, e.g. Catalogue.Product", nameof(reads));
        if (uses is { Count: > 0 })
        {
            if (kind != ContractKind.CommandHandler)
                throw new ArgumentException($"Contract {name} is not a command handler; only a command handler uses ports", nameof(uses));
            if (uses.Any(u => string.IsNullOrEmpty(u) || !u.Contains('.')))
                throw new ArgumentException($"Contract {name}: uses must be qualified port names, e.g. Customers.TaxRegistry", nameof(uses));
            if (uses.Distinct().Count() != uses.Count)
                throw new ArgumentException($"Contract {name}: uses lists a port twice", nameof(uses));
        }
        if (output is FieldType.Id or FieldType.Ref or FieldType.Enum)
            throw new ArgumentException($"Contract {name}: a calculation's output is string, int, decimal, bool, date or datetime, not {output}", nameof(output));
        Name = name;
        Feature = feature;
        Kind = kind;
        Input = input;
        Output = output;
        Reads = reads.ToArray();
        Event = @event;
        Uses = (uses ?? []).ToArray();
        if (data is not null && kind != ContractKind.CommandHandler) throw new ArgumentException("Only command handlers declare data capabilities.", nameof(data));
        Data = data;
    }

    static void RequireInputWithoutEvent(string name, string kind, string input, string? @event)
    {
        if (!input.Contains('.')) throw new ArgumentException($"Contract {name}: the input must be qualified, e.g. Catalogue.Product", nameof(input));
        if (@event != null) throw new ArgumentException($"Contract {name} is {kind}; only event handlers declare an event", nameof(@event));
    }

    public string Name { get; }
    /// <summary>Folder name of the declaring feature, e.g. catalogue.</summary>
    public string Feature { get; }
    public ContractKind Kind { get; }
    /// <summary>Qualified name of the input entity, e.g. Catalogue.Product; the empty string for an event handler
    /// (see <see cref="HasInput"/>).</summary>
    public string Input { get; }
    /// <summary>True for a calculation, rule, command handler and approver resolver, which receive a record. False for an
    /// event handler (it receives its event) and for a row filter (it receives no record; see
    /// <see cref="FilteredEntity"/>).</summary>
    public bool HasInput => Kind switch
    {
        ContractKind.Calculation or ContractKind.Rule or ContractKind.CommandHandler or ContractKind.ApproverResolver => true,
        ContractKind.EventHandler or ContractKind.RowFilter => false,
        _ => throw new ArgumentOutOfRangeException(nameof(Kind), Kind, null),
    };
    /// <summary>For a row filter: the qualified entity whose reads it narrows (<see cref="Input"/>); null for the other
    /// kinds.</summary>
    public string? FilteredEntity => Kind == ContractKind.RowFilter ? Input : null;
    /// <summary>An event handler's event, qualified (e.g. Catalogue.ProductRepriced); null for the other kinds.</summary>
    public string? Event { get; }
    /// <summary>The value type of a calculation; null for the other kinds.</summary>
    public FieldType? Output { get; }
    /// <summary>Qualified names of the entities named in <c>reads</c>, in declaration order.</summary>
    public IReadOnlyList<string> Reads { get; }

    /// <summary>Qualified names of the ports a command handler calls, in declaration order; empty when absent and for every
    /// other kind.</summary>
    public IReadOnlyList<string> Uses { get; }
    public HandlerDataDef? Data { get; }

    /// <summary>e.g. Catalogue.IsPremium.</summary>
    public string QualifiedName => $"{Naming.PascalCase(Feature)}.{Name}";
}

/// <summary>Qualified service operations available inside a handler transaction.</summary>
public sealed record HandlerDataDef(IReadOnlyList<string> Queries, IReadOnlyList<string> Creates, IReadOnlyList<string> Commands);
