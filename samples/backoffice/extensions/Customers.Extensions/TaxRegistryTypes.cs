namespace Customers.Extensions;

/// <summary>The input of Customers.TaxRegistry.Verify; the properties are exactly the declared fields.</summary>
public sealed record TaxNumberQuery(string? TaxNumber, string? Country);

/// <summary>The output of Customers.TaxRegistry.Verify; the properties are exactly the declared fields.</summary>
public sealed record TaxNumberCheck(bool? Valid, string? TaxNumber);
