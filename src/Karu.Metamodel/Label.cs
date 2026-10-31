namespace Karu.Metamodel;

/// <summary>Translatable text: a stable key and the default (English) text derived from names.</summary>
public sealed record Label(string Key, string Text)
{
    public static Label ForEntity(string feature, string entity) =>
        new($"{feature}.{entity}", Naming.LabelText(entity));

    public static Label ForField(string feature, string entity, string field) =>
        new($"{feature}.{entity}.{field}", Naming.LabelText(field));

    public static Label ForEnumValue(string feature, string entity, string field, string value) =>
        new($"{feature}.{entity}.{field}.{value}", Naming.LabelText(value));
}
