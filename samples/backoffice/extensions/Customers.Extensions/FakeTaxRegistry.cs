using System.Text.RegularExpressions;
using Karu.Extensions.Sdk;

namespace Customers.Extensions;

/// <summary>Development adapter of Customers.TaxRegistry: no network and no settings. It removes spaces, dots and dashes,
/// upper-cases the number and calls it valid when it is two letters and 8 to 12 letters or digits, starting with the
/// country. It answers the normalised number, or none when invalid.</summary>
public sealed partial class FakeTaxRegistry : PortAdapter
{
    [GeneratedRegex("^[A-Z]{2}[A-Z0-9]{8,12}$")]
    private static partial Regex Shape();

    public Task<TaxNumberCheck> Verify(TaxNumberQuery input, PortCallContext context)
    {
        var number = new string((input.TaxNumber ?? "").Where(c => c is not (' ' or '.' or '-')).ToArray()).ToUpperInvariant();
        var country = (input.Country ?? "").ToUpperInvariant();
        var valid = Shape().IsMatch(number) && number.StartsWith(country, StringComparison.Ordinal);
        return Task.FromResult(new TaxNumberCheck(valid, valid ? number : null));
    }
}
