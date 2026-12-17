namespace Karu.Tests;

/// <summary>Members of the golden SQL tests: the bound-value forms and extra literals in which the providers differ.</summary>
internal static partial class Dialect
{
    /// <summary>The bound form of a LIKE pattern: the ASCII letters lowered, other characters kept, as the provider binds it.</summary>
    public static string LikeParam(string pattern) =>
        string.Create(pattern.Length, pattern, static (span, source) =>
        {
            for (var i = 0; i < source.Length; i++)
                span[i] = source[i] is >= 'A' and <= 'Z' ? (char)(source[i] + ('a' - 'A')) : source[i];
        });

    /// <summary>The bound form of a decimal value in a query parameter: a <see cref="decimal"/> with the scale of 2.</summary>
    public static object Decimal(decimal value) => decimal.Round(value, 2);
}
