using Karu.Extensions.Sdk;

namespace Ports.Extensions;

/// <summary>The good adapter: every operation of Customers.TaxRegistry, with its two settings.</summary>
[PortSetting("baseUrl")]
[PortSetting("apiKey")]
public sealed class FakeTaxRegistry : PortAdapter
{
    public Task<TaxNumberCheck> Verify(TaxNumberQuery input, PortCallContext context) => Task.FromResult(new TaxNumberCheck { Valid = input.TaxNumber == "DE123" });
    public Task<LocateResult> Locate(LocateQuery input, PortCallContext context) => Task.FromResult(new LocateResult { Found = input.BillTo?.PostalCode == "10115" });
    public Task<ProbeResult> Probe(ProbeQuery input, PortCallContext context) => Task.FromResult(new ProbeResult { Seen = input.Since });
}

/// <summary>Nullable value types are accepted for every scalar field.</summary>
public sealed class NullableRegistry : PortAdapter
{
    public Task<TaxNumberCheckN> Verify(TaxNumberQuery input, PortCallContext context) => Task.FromResult(new TaxNumberCheckN());
    public Task<LocateResultN> Locate(LocateQuery input, PortCallContext context) => Task.FromResult(new LocateResultN());
    public Task<ProbeResultN> Probe(ProbeQueryN input, PortCallContext context) => Task.FromResult(new ProbeResultN());
}

public abstract class AbstractRegistry : PortAdapter { }

internal sealed class HiddenRegistry : PortAdapter { }

public sealed class ArgumentRegistry(string url) : PortAdapter
{
    public string Url { get; } = url;
}

public sealed class ThrowingRegistry : PortAdapter
{
    public ThrowingRegistry() => throw new InvalidOperationException("no network in the fixture");
}

/// <summary>Not a PortAdapter, so no candidate for any binding.</summary>
public sealed class NotAnAdapter { }

/// <summary>Needs a setting (region) the fixture binding does not give.</summary>
[PortSetting("baseUrl")]
[PortSetting("region")]
public sealed class NeedsRegionRegistry : PortAdapter
{
    public Task<TaxNumberCheck> Verify(TaxNumberQuery input, PortCallContext context) => Task.FromResult(new TaxNumberCheck());
    public Task<LocateResult> Locate(LocateQuery input, PortCallContext context) => Task.FromResult(new LocateResult());
    public Task<ProbeResult> Probe(ProbeQuery input, PortCallContext context) => Task.FromResult(new ProbeResult());
}

/// <summary>No method for Locate.</summary>
public sealed class NoLocateRegistry : PortAdapter
{
    public Task<TaxNumberCheck> Verify(TaxNumberQuery input, PortCallContext context) => Task.FromResult(new TaxNumberCheck());
    public Task<ProbeResult> Probe(ProbeQuery input, PortCallContext context) => Task.FromResult(new ProbeResult());
}

/// <summary>Verify answers valid as a string, the model says bool.</summary>
public sealed class WrongOutputRegistry : PortAdapter
{
    public Task<TaxNumberCheckText> Verify(TaxNumberQuery input, PortCallContext context) => Task.FromResult(new TaxNumberCheckText());
    public Task<LocateResult> Locate(LocateQuery input, PortCallContext context) => Task.FromResult(new LocateResult());
    public Task<ProbeResult> Probe(ProbeQuery input, PortCallContext context) => Task.FromResult(new ProbeResult());
}

/// <summary>The Verify input has a Region property the model does not declare.</summary>
public sealed class ExtraInputRegistry : PortAdapter
{
    public Task<TaxNumberCheck> Verify(TaxNumberQueryWithRegion input, PortCallContext context) => Task.FromResult(new TaxNumberCheck());
    public Task<LocateResult> Locate(LocateQuery input, PortCallContext context) => Task.FromResult(new LocateResult());
    public Task<ProbeResult> Probe(ProbeQuery input, PortCallContext context) => Task.FromResult(new ProbeResult());
}

/// <summary>The Verify input lacks the property of the field country.</summary>
public sealed class NoCountryRegistry : PortAdapter
{
    public Task<TaxNumberCheck> Verify(TaxNumberQueryNoCountry input, PortCallContext context) => Task.FromResult(new TaxNumberCheck());
    public Task<LocateResult> Locate(LocateQuery input, PortCallContext context) => Task.FromResult(new LocateResult());
    public Task<ProbeResult> Probe(ProbeQuery input, PortCallContext context) => Task.FromResult(new ProbeResult());
}

/// <summary>The value-object type of Locate lacks the part postalCode.</summary>
public sealed class ShortAddressRegistry : PortAdapter
{
    public Task<TaxNumberCheck> Verify(TaxNumberQuery input, PortCallContext context) => Task.FromResult(new TaxNumberCheck());
    public Task<LocateResult> Locate(LocateQueryShort input, PortCallContext context) => Task.FromResult(new LocateResult());
    public Task<ProbeResult> Probe(ProbeQuery input, PortCallContext context) => Task.FromResult(new ProbeResult());
}

/// <summary>Verify has no context parameter.</summary>
public sealed class NoContextRegistry : PortAdapter
{
    public Task<TaxNumberCheck> Verify(TaxNumberQuery input) => Task.FromResult(new TaxNumberCheck());
    public Task<LocateResult> Locate(LocateQuery input, PortCallContext context) => Task.FromResult(new LocateResult());
    public Task<ProbeResult> Probe(ProbeQuery input, PortCallContext context) => Task.FromResult(new ProbeResult());
}

/// <summary>Two methods named Verify.</summary>
public sealed class TwoVerifyRegistry : PortAdapter
{
    public Task<TaxNumberCheck> Verify(TaxNumberQuery input, PortCallContext context) => Task.FromResult(new TaxNumberCheck());
    public Task<TaxNumberCheck> Verify(TaxNumberQuery input, PortCallContext context, int attempt) => Task.FromResult(new TaxNumberCheck());
    public Task<LocateResult> Locate(LocateQuery input, PortCallContext context) => Task.FromResult(new LocateResult());
    public Task<ProbeResult> Probe(ProbeQuery input, PortCallContext context) => Task.FromResult(new ProbeResult());
}

/// <summary>The Verify output has a Score property the model does not declare (the gateway would refuse every answer).</summary>
public sealed class ExtraOutputRegistry : PortAdapter
{
    public Task<TaxNumberCheckWithScore> Verify(TaxNumberQuery input, PortCallContext context) => Task.FromResult(new TaxNumberCheckWithScore());
    public Task<LocateResult> Locate(LocateQuery input, PortCallContext context) => Task.FromResult(new LocateResult());
    public Task<ProbeResult> Probe(ProbeQuery input, PortCallContext context) => Task.FromResult(new ProbeResult());
}

/// <summary>The Locate value-object type has a City property that is not a part of Customers.Address.</summary>
public sealed class ExtraPartRegistry : PortAdapter
{
    public Task<TaxNumberCheck> Verify(TaxNumberQuery input, PortCallContext context) => Task.FromResult(new TaxNumberCheck());
    public Task<LocateResult> Locate(LocateQueryWide input, PortCallContext context) => Task.FromResult(new LocateResult());
    public Task<ProbeResult> Probe(ProbeQuery input, PortCallContext context) => Task.FromResult(new ProbeResult());
}
