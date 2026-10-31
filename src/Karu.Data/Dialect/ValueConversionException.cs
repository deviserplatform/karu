namespace Karu.Data.Dialect;

/// <summary>A value cannot be stored or read in a dialect's storage form of its field.</summary>
public sealed class ValueConversionException(string message, Exception? inner = null) : Exception(message, inner);
