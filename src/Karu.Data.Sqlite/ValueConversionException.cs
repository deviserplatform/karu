namespace Karu.Data.Sqlite;

/// <summary>A value cannot be stored or read in the SQLite storage form of its field.</summary>
public sealed class ValueConversionException(string message, Exception? inner = null) : Exception(message, inner);
