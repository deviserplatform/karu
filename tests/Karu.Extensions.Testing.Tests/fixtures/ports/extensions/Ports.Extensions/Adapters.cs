using System.Net.Http.Json;
using Karu.Extensions.Sdk;

namespace Ports.Extensions;

public sealed record TaxNumberQuery { public string? TaxNumber { get; init; } public string? Country { get; init; } }
public sealed record TaxNumberCheck { public bool? Valid { get; init; } public string? TaxNumber { get; init; } }
public sealed record TaxNumberCheckWithScore { public bool? Valid { get; init; } public string? TaxNumber { get; init; } public int Score { get; init; } }

/// <summary>The fixture's HTTP adapter: POSTs the input as JSON to baseUrl/verify with the bearer key and the
/// idempotency key, and reads the answer as JSON.</summary>
[PortSetting("baseUrl")]
[PortSetting("apiKey")]
public sealed class HttpTaxRegistry : PortAdapter
{
    public async Task<TaxNumberCheck> Verify(TaxNumberQuery input, PortCallContext context)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, context.Settings["baseUrl"] + "/verify") { Content = JsonContent.Create(input) };
        request.Headers.Authorization = new("Bearer", context.Settings["apiKey"]);
        request.Headers.Add("Idempotency-Key", context.IdempotencyKey);
        using var response = await context.Http.SendAsync(request, context.CancellationToken);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<TaxNumberCheck>(context.CancellationToken))!;
    }
}

/// <summary>Answers without a network; needs no settings.</summary>
public sealed class LocalTaxRegistry : PortAdapter
{
    public Task<TaxNumberCheck> Verify(TaxNumberQuery input, PortCallContext context) =>
        Task.FromResult(new TaxNumberCheck { Valid = input.TaxNumber == "DE123456789", TaxNumber = input.TaxNumber });
}

/// <summary>Reports its call context, to show what the helper passes.</summary>
[PortSetting("region")]
public sealed class EchoTaxRegistry : PortAdapter
{
    public Task<TaxNumberCheck> Verify(TaxNumberQuery input, PortCallContext context) =>
        Task.FromResult(new TaxNumberCheck
        {
            Valid = true,
            TaxNumber = $"{context.Port}|{context.Operation}|{context.RequestId}|{context.IdempotencyKey}|{context.Settings["region"]}|{context.Http.Timeout.TotalSeconds}",
        });
}

/// <summary>Never answers within the timeout.</summary>
public sealed class SlowTaxRegistry : PortAdapter
{
    public async Task<TaxNumberCheck> Verify(TaxNumberQuery input, PortCallContext context)
    {
        await Task.Delay(TimeSpan.FromSeconds(30), context.CancellationToken);
        return new TaxNumberCheck();
    }
}

/// <summary>Output type with a property the port does not declare (KARU932).</summary>
public sealed class ScoringTaxRegistry : PortAdapter
{
    public Task<TaxNumberCheckWithScore> Verify(TaxNumberQuery input, PortCallContext context) => Task.FromResult(new TaxNumberCheckWithScore());
}
