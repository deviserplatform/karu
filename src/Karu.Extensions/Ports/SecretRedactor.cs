using Karu.Extensions.Sdk;

namespace Karu.Extensions.Ports;

/// <summary>Replaces resolved setting values in a text by <c>***</c> (design D1.12): values of 4 or more characters,
/// longest first; shorter values are kept because they would mangle the text.</summary>
public sealed class SecretRedactor
{
    public const int MinLength = 4;
    readonly string[] _values;

    public SecretRedactor(IEnumerable<string> values) =>
        _values = values.Where(v => v is { Length: >= MinLength }).Distinct(StringComparer.Ordinal)
            .OrderByDescending(v => v.Length).ThenBy(v => v, StringComparer.Ordinal).ToArray();

    /// <summary>Built from every value of every port's resolved settings.</summary>
    public SecretRedactor(IReadOnlyDictionary<string, PortSettings> settings)
        : this(settings.Values.SelectMany(s => s.Keys.Select(k => s[k]))) { }

    public string Redact(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        foreach (var value in _values) text = text.Replace(value, "***", StringComparison.Ordinal);
        return text;
    }
}
