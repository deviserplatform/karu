namespace Karu.Tests;

internal static partial class Dialect
{
    /// <summary>True when a decimal query parameter reaches the database as a double.</summary>
    public static bool QueriesDecimalParameterIsDouble => false;

    /// <summary>True when a stored integer column is 32-bit, so a value beyond Int32 is refused on write.</summary>
    public static bool QueriesStoredIntIsInt32 => true;
}
