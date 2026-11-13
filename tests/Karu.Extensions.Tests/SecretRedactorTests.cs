using Karu.Extensions.Ports;
using Karu.Extensions.Sdk;

namespace Karu.Extensions.Tests;

public class SecretRedactorTests
{
    [Fact]
    public void Values_of_four_or_more_characters_are_replaced()
    {
        var r = new SecretRedactor(["k-7f3c9a", "abcd"]);
        Assert.Equal("boom *** and *** and ***", r.Redact("boom k-7f3c9a and abcd and k-7f3c9a"));
    }

    [Fact]
    public void Longest_first_with_overlapping_values()
    {
        var r = new SecretRedactor(["k-7f3c", "k-7f3c9a"]);
        Assert.Equal("key ***", r.Redact("key k-7f3c9a"));   // not "***9a"
        Assert.Equal("*** and ***", new SecretRedactor(["abcd", "abcdef"]).Redact("abcdef and abcd"));
    }

    [Fact]
    public void Shorter_values_are_kept()
    {
        var r = new SecretRedactor(["abc", "", "k-7f3c9a"]);
        Assert.Equal("abc stays, *** goes", r.Redact("abc stays, k-7f3c9a goes"));
    }

    [Fact]
    public void Texts_without_values_are_unchanged()
    {
        var r = new SecretRedactor(["k-7f3c9a"]);
        Assert.Equal("nothing here", r.Redact("nothing here"));
        Assert.Equal("", r.Redact(""));
        Assert.Equal("x", new SecretRedactor(Array.Empty<string>()).Redact("x"));
    }

    [Fact]
    public void Built_from_resolved_settings_and_usable_as_a_func()
    {
        var settings = new Dictionary<string, PortSettings>
        {
            ["A.B"] = new(new Dictionary<string, string> { ["apiKey"] = "k-7f3c9a", ["x"] = "ab" }),
            ["C.D"] = new(new Dictionary<string, string> { ["url"] = "https://registry.example" }),
        };
        Func<string, string> redact = new SecretRedactor(settings).Redact;
        Assert.Equal("*** / *** / ab", redact("k-7f3c9a / https://registry.example / ab"));
    }
}
