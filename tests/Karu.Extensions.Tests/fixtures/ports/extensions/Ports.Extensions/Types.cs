namespace Ports.Extensions;

// Operation types of the fixture port Customers.TaxRegistry (the good shapes, and the broken ones the cases use).

public sealed record TaxNumberQuery { public string? TaxNumber { get; init; } public string? Country { get; init; } }
public sealed record TaxNumberCheck { public bool Valid { get; init; } }
public sealed record BillToAddress { public string? Line1 { get; init; } public string? PostalCode { get; init; } }
public sealed record LocateQuery { public BillToAddress? BillTo { get; init; } }
public sealed record LocateResult { public bool Found { get; init; } }
public sealed record ProbeQuery
{
    public int Attempt { get; init; }
    public decimal Limit { get; init; }
    public bool Strict { get; init; }
    public DateOnly Since { get; init; }
    public DateTime AsOf { get; init; }
}
public sealed record ProbeResult { public DateOnly Seen { get; init; } }

// Nullable forms of the same shapes.
public sealed record ProbeQueryN
{
    public int? Attempt { get; init; }
    public decimal? Limit { get; init; }
    public bool? Strict { get; init; }
    public DateOnly? Since { get; init; }
    public DateTime? AsOf { get; init; }
}
public sealed record TaxNumberCheckN { public bool? Valid { get; init; } }
public sealed record LocateResultN { public bool? Found { get; init; } }
public sealed record ProbeResultN { public DateOnly? Seen { get; init; } }

// Broken shapes.
public sealed record TaxNumberCheckText { public string? Valid { get; init; } }
public sealed record TaxNumberQueryWithRegion { public string? TaxNumber { get; init; } public string? Country { get; init; } public string? Region { get; init; } }
public sealed record TaxNumberQueryNoCountry { public string? TaxNumber { get; init; } }
public sealed record ShipToAddress { public string? Line1 { get; init; } }
public sealed record LocateQueryShort { public ShipToAddress? BillTo { get; init; } }
public sealed record TaxNumberCheckWithScore { public bool Valid { get; init; } public int Score { get; init; } }
public sealed record BillToAddressWithCity { public string? Line1 { get; init; } public string? PostalCode { get; init; } public string? City { get; init; } }
public sealed record LocateQueryWide { public BillToAddressWithCity? BillTo { get; init; } }
