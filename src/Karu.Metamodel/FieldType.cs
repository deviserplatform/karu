namespace Karu.Metamodel;

/// <summary>Field types. <see cref="Ref"/> is a reference to another entity; its value is the target's id.</summary>
public enum FieldType { Id, String, Int, Decimal, Bool, Date, DateTime, Enum, Ref, Value }
