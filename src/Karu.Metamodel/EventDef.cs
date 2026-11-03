namespace Karu.Metamodel;

/// <summary>A domain event of a feature (add-handlers-and-events design D2). It fires only when a command lists it in
/// <c>emits</c>; its fields are filled from the command's input, then from the record as written.</summary>
public sealed record EventDef
{
    /// <param name="name">Event name, e.g. ProductRepriced.</param>
    /// <param name="feature">Folder name of the declaring feature, e.g. catalogue.</param>
    /// <param name="fields">Payload fields in declaration order; names are unique.</param>
    public EventDef(string name, string feature, IReadOnlyList<EventFieldDef> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        if (fields.GroupBy(f => f.Name).FirstOrDefault(g => g.Count() > 1) is { } twice)
            throw new ArgumentException($"Event {name} declares field '{twice.Key}' twice", nameof(fields));
        Name = name;
        Feature = feature;
        Fields = fields.ToArray();
    }

    public string Name { get; }
    /// <summary>Folder name of the declaring feature, e.g. catalogue.</summary>
    public string Feature { get; }
    /// <summary>Payload fields in declaration order.</summary>
    public IReadOnlyList<EventFieldDef> Fields { get; }

    /// <summary>e.g. Catalogue.ProductRepriced.</summary>
    public string QualifiedName => $"{Naming.PascalCase(Feature)}.{Name}";

    /// <summary>The payload field of that name, or null.</summary>
    public EventFieldDef? Field(string name) => Fields.FirstOrDefault(f => f.Name == name);
}

/// <summary>A payload field of an event: string, int, decimal, bool, date or datetime.</summary>
public sealed record EventFieldDef
{
    public EventFieldDef(string name, FieldType type)
    {
        if (type is not (FieldType.String or FieldType.Int or FieldType.Decimal or FieldType.Bool or FieldType.Date or FieldType.DateTime))
            throw new ArgumentException($"Event field {name}: an event field is string, int, decimal, bool, date or datetime, not {type}", nameof(type));
        Name = name;
        Type = type;
    }

    public string Name { get; }
    public FieldType Type { get; }
}

/// <summary>A subscriber of a feature: the event handler contract <see cref="Handler"/> runs when <see cref="Event"/>
/// fires, inside the command's transaction (ADR-0028).</summary>
public sealed record SubscriberDef
{
    /// <param name="event">Qualified event name, e.g. Catalogue.ProductRepriced (an event of any feature).</param>
    /// <param name="handler">Qualified event handler contract name, e.g. Catalogue.RecordPriceChange.</param>
    /// <param name="feature">Folder name of the declaring feature, e.g. catalogue.</param>
    public SubscriberDef(string @event, string handler, string feature)
    {
        if (!@event.Contains('.'))
            throw new ArgumentException($"Subscriber {handler}: the event must be qualified, e.g. Catalogue.ProductRepriced", nameof(@event));
        if (!handler.Contains('.'))
            throw new ArgumentException($"Subscriber on {@event}: the handler must be qualified, e.g. Catalogue.RecordPriceChange", nameof(handler));
        Event = @event;
        Handler = handler;
        Feature = feature;
    }

    /// <summary>Qualified event name, e.g. Catalogue.ProductRepriced.</summary>
    public string Event { get; }
    /// <summary>Qualified event handler contract name, e.g. Catalogue.RecordPriceChange.</summary>
    public string Handler { get; }
    /// <summary>Folder name of the declaring feature, e.g. catalogue.</summary>
    public string Feature { get; }
}
