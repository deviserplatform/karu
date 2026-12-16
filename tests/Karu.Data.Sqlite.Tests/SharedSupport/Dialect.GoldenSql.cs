namespace Karu.Tests;

/// <summary>Members of the golden SQL tests: the bound-value forms and extra literals in which the providers differ.</summary>
internal static partial class Dialect
{
    /// <summary>The bound form of a LIKE pattern: unchanged here, because SQLite folds case itself.</summary>
    public static string LikeParam(string pattern) => pattern;

    /// <summary>The bound form of a decimal value in a query parameter: a <see cref="double"/> here.</summary>
    public static object Decimal(decimal value) => (double)value;
}
