namespace Karu.Metamodel;

/// <summary>What a command does. <see cref="Custom"/> is a transition, sets or handler command; the others are explicit forms
/// of the built-in standard commands, which use their entity's permission lists.</summary>
public enum CommandKind { Custom, Create, Update, Delete }

/// <summary>The state move of a command.</summary>
/// <param name="Field">The state field, e.g. status.</param>
/// <param name="From">The states the command starts from, in declaration order (one or more).</param>
/// <param name="To">The state the command moves to.</param>
public sealed record TransitionDef(string Field, IReadOnlyList<string> From, string To);

/// <summary>The kind of a <c>sets</c> value.</summary>
public enum SetTokenKind { Input, Now, User }

/// <summary>A <c>sets</c> value: <c>$input.&lt;name&gt;</c>, <c>$now</c> or <c>$user</c>.</summary>
/// <param name="InputName">The input's name for <see cref="SetTokenKind.Input"/>; null otherwise.</param>
public sealed record SetToken
{
    public SetToken(SetTokenKind kind, string? inputName = null)
    {
        if (kind == SetTokenKind.Input && string.IsNullOrEmpty(inputName))
            throw new ArgumentException("an $input token needs an input name", nameof(inputName));
        if (kind != SetTokenKind.Input && inputName != null)
            throw new ArgumentException($"a {kind} token has no input name", nameof(inputName));
        Kind = kind;
        InputName = inputName;
    }

    public SetTokenKind Kind { get; }
    public string? InputName { get; }

    public static SetToken Now { get; } = new(SetTokenKind.Now);
    public static SetToken User { get; } = new(SetTokenKind.User);
    public static SetToken Input(string name) => new(SetTokenKind.Input, name);

    /// <summary>Parses <c>$now</c>, <c>$user</c> or <c>$input.&lt;name&gt;</c> (exact text); null for anything else.</summary>
    public static SetToken? TryParse(string text) => text switch
    {
        "$now" => Now,
        "$user" => User,
        _ when text.StartsWith("$input.", StringComparison.Ordinal) && text.Length > "$input.".Length
            && !text["$input.".Length..].Contains('.') => Input(text["$input.".Length..]),
        _ => null,
    };

    /// <summary>The YAML text of the token, e.g. <c>$input.reason</c>.</summary>
    public override string ToString() => Kind switch
    {
        SetTokenKind.Now => "$now",
        SetTokenKind.User => "$user",
        _ => "$input." + InputName,
    };
}

/// <summary>One <c>sets</c> entry: the entity field the command sets and where the value comes from.</summary>
public sealed record SetDef(string Field, SetToken Token);

/// <summary>A command of a feature (ADR-0023), run on one live record of <see cref="Entity"/>.</summary>
public sealed record CommandDef
{
    /// <param name="name">Command name, e.g. PublishProduct.</param>
    /// <param name="feature">Folder name of the feature that declares the command, e.g. catalogue.</param>
    /// <param name="entity">Qualified name of the entity the command runs on, e.g. Catalogue.Product.</param>
    /// <param name="roles">The command's own permission list; empty when absent and always empty for a
    /// <c>kind</c> command, which uses its entity's lists.</param>
    /// <param name="handler">Qualified name of the command handler contract, e.g. Catalogue.ApplyPriceChange; null when
    /// the command has none.</param>
    /// <param name="emits">Qualified names of the events the command fires, in declaration order; empty when null.</param>
    /// <param name="collection">The collection item the command edits (add-collection-commands); null when none. Its
    /// input must be the derived input: the key, the fields, then the new-key input on change.</param>
    public CommandDef(
        string name, string feature, string entity, CommandKind kind, TransitionDef? transition, ConditionDef? availableWhen,
        IReadOnlyList<FieldDef> input, IReadOnlyList<SetDef> sets, IReadOnlyList<string> roles,
        string? handler = null, IReadOnlyList<string>? emits = null, CollectionActionDef? collection = null)
    {
        if (!entity.Contains('.')) throw new ArgumentException($"Command {name}: the entity must be qualified, e.g. Catalogue.Product", nameof(entity));
        if (kind == CommandKind.Custom && transition == null && sets.Count == 0 && handler == null && collection == null)
            throw new ArgumentException($"Command {name} declares neither a transition, sets, a handler nor a collection action");
        if (collection != null)
        {
            if (kind != CommandKind.Custom || transition != null || sets.Count > 0)
                throw new ArgumentException($"Command {name}: a collection action belongs to a custom command without a transition or sets");
            string[] derived = [collection.Key, .. collection.Fields, .. collection.NewKeyInput is { } nk ? [nk] : Array.Empty<string>()];
            if (!input.Select(f => f.Name).SequenceEqual(derived))
                throw new ArgumentException($"Command {name}: the input of a collection action must be {string.Join(", ", derived)}", nameof(input));
        }
        if (handler != null && !handler.Contains('.'))
            throw new ArgumentException($"Command {name}: the handler must be a qualified contract name, e.g. Catalogue.ApplyPriceChange", nameof(handler));
        emits ??= [];
        if (emits.Any(e => !e.Contains('.')))
            throw new ArgumentException($"Command {name}: emits must be qualified event names, e.g. Catalogue.ProductRepriced", nameof(emits));
        if (kind != CommandKind.Custom && (transition != null || input.Count > 0 || sets.Count > 0))
            throw new ArgumentException($"Command {name} of kind {kind} cannot declare a transition, input or sets");
        if (kind != CommandKind.Custom && roles.Count > 0)
            throw new ArgumentException($"Command {name} of kind {kind} uses its entity's permission lists, not roles of its own");
        if (kind == CommandKind.Create && availableWhen != null)
            throw new ArgumentException($"Command {name} of kind create cannot declare availableWhen");
        Name = name;
        Feature = feature;
        Entity = entity;
        Kind = kind;
        Transition = transition;
        AvailableWhen = availableWhen;
        Input = input.ToArray();
        Sets = sets.ToArray();
        Roles = roles.ToArray();
        Handler = handler;
        Emits = emits.ToArray();
        Collection = collection;
        Label = new Label($"{feature}.commands.{name}", Naming.LabelText(name));
    }

    /// <summary>Platform-only permission, never an ordinary application role.</summary>
    public bool SystemOnly { get; init; }

    /// <summary>The input that carries the request key of an idempotent command (add-idempotent-commands D1): a
    /// declared, required string input; null when the command is not idempotent.</summary>
    /// <exception cref="ArgumentException">On a kind command, or the input is not a required string input.</exception>
    public string? Idempotent
    {
        get => _idempotent;
        init => _idempotent = value is null ? null
            : Kind != CommandKind.Custom ? throw new ArgumentException($"Command {Name} of kind {Kind} cannot be idempotent")
            : Collection != null ? throw new ArgumentException($"Command {Name} edits a collection item, so it cannot be idempotent")
            : Input.Any(f => f.Name == value && f.Type == FieldType.String && f.Required) ? value
            : throw new ArgumentException($"Command {Name}: the idempotent input '{value}' must be a declared, required string input");
    }
    readonly string? _idempotent;

    public string Name { get; }
    /// <summary>Folder name of the declaring feature (the command URL segment), e.g. catalogue.</summary>
    public string Feature { get; }
    /// <summary>Qualified name of the entity, e.g. Catalogue.Product.</summary>
    public string Entity { get; }
    public CommandKind Kind { get; }
    public TransitionDef? Transition { get; }
    public ConditionDef? AvailableWhen { get; }
    /// <summary>Input fields in declaration order.</summary>
    public IReadOnlyList<FieldDef> Input { get; }
    /// <summary><c>sets</c> entries in declaration order.</summary>
    public IReadOnlyList<SetDef> Sets { get; }
    public IReadOnlyList<string> Roles { get; }
    /// <summary>Qualified name of the command handler contract, e.g. Catalogue.ApplyPriceChange; null when none.</summary>
    public string? Handler { get; }
    /// <summary>Qualified names of the events the command fires, in declaration order; empty when none.</summary>
    public IReadOnlyList<string> Emits { get; }
    /// <summary>The collection item the command edits (add-collection-commands); null when it edits none.</summary>
    public CollectionActionDef? Collection { get; }
    /// <summary>Key <c>&lt;feature&gt;.commands.&lt;Name&gt;</c>, text from the name, e.g. "Publish product".</summary>
    public Label Label { get; }

    public string QualifiedName => $"{Naming.PascalCase(Feature)}.{Name}";

    /// <summary>Qualified names of the command's rule contracts (e.g. Catalogue.ProductIsComplete), in declaration
    /// order; empty when it has none. A delete command takes no rules.</summary>
    public IReadOnlyList<string> Rules
    {
        get => _rules;
        init => _rules = Kind == CommandKind.Delete && value.Count > 0
            ? throw new ArgumentException($"Command {Name} of kind delete cannot have rules")
            : EntityDef.Qualified(value, $"Command {Name}");
    }
    readonly IReadOnlyList<string> _rules = [];
}
